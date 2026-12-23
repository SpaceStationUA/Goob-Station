// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.Database;
using Content.Shared._Pirate.Administration;
using Content.Shared.CCVar;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server.Connection;

public sealed partial class ConnectionManager
{
    [Dependency] private readonly UserDbDataManager _userDb = default!;

    // Connecting and the accepted channel share the same NetUserData instance. A second
    // connection can have the same UUID before the old channel has disconnected.
    private readonly ConditionalWeakTable<NetUserData, InstallationCheck> _installationChecks = new();

    private sealed class InstallationCheck(int connectionId)
    {
        public readonly int ConnectionId = connectionId;
        public readonly TaskCompletionSource<Guid> Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private void InitializeInstallationBans()
    {
        _netMgr.RegisterNetMessage<MsgPirateInstallation>(OnInstallationReply);
        _userDb.AddOnLoadPlayer(CheckInstallationAsync);
    }

    private void PrepareInstallationCheck(NetConnectingArgs args, int connectionId)
    {
        if (args.AuthType == LoginType.LoggedIn && _cfg.GetCVar(CCVars.BanHardwareIds) &&
            _cfg.GetCVar(CCVars.PirateInstallationBans))
            _installationChecks.Add(args.UserData, new InstallationCheck(connectionId));
    }

    private void OnInstallationReply(MsgPirateInstallation message)
    {
        if (_installationChecks.TryGetValue(message.MsgChannel.UserData, out var check))
            check.Reply.TrySetResult(message.Id);
    }

    private async Task CheckInstallationAsync(ICommonSession session, CancellationToken cancel)
    {
        var channel = session.Channel;
        if (!_installationChecks.TryGetValue(channel.UserData, out var check))
            return;

        Guid installationId;
        try
        {
            channel.SendMessage(new MsgPirateInstallation());
            installationId = await check.Reply.Task.WaitAsync(TimeSpan.FromSeconds(30), cancel);
        }
        catch (TimeoutException)
        {
            channel.Disconnect(Loc.GetString("pirate-installation-timeout"));
            throw new OperationCanceledException("Installation check timed out.");
        }
        finally
        {
            _installationChecks.Remove(channel.UserData);
        }

        cancel.ThrowIfCancellationRequested();
        var (issuedId, banId) = await _db.CheckPirateInstallationAsync(
            check.ConnectionId, session.UserId, installationId, cancel);
        cancel.ThrowIfCancellationRequested();

        if (banId is { } id)
        {
            _sawmill.Info("Denied {UserId} on installation match for server ban #{BanId}", session.UserId, id);
            channel.Disconnect(Loc.GetString("pirate-installation-banned", ("id", id)));
            throw new OperationCanceledException("Installation matched an active server ban.");
        }

        if (issuedId is { } token)
            channel.SendMessage(new MsgPirateInstallation { Id = token });
    }
}
