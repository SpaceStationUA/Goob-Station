// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Threading;
using System.Threading.Tasks;
using Content.Server.Administration.Systems;
using Content.Server.Database;
using Content.Shared._Pirate.Administration;
using Content.Shared.CCVar;
using Content.Shared.Database;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server.Connection;

public sealed partial class ConnectionManager
{
    [Dependency] private readonly UserDbDataManager _userDb = default!;
    [Dependency] private readonly IEntityManager _entities = default!;

    // Connecting and the accepted channel share the same NetUserData instance. A second
    // connection can have the same UUID before the old channel has disconnected.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<NetUserData, InstallationCheck> _installationChecks = new();

    private sealed class InstallationCheck(int connectionId, bool accountOnly)
    {
        public readonly int ConnectionId = connectionId;
        public readonly bool AccountOnly = accountOnly;
        public TaskCompletionSource<PirateInstallationReport>? Reply;
    }

    private void InitializeInstallationBans()
    {
        _netMgr.RegisterNetMessage<MsgPirateInstallation>(OnInstallationReply);
        _userDb.AddOnLoadPlayer(CheckInstallationAsync);
    }

    internal void PrepareInstallationCheck(NetConnectingArgs args, int connectionId)
    {
        if (args.AuthType != LoginType.LoggedIn)
            return;

        var accountOnly = !_cfg.GetCVar(CCVars.BanHardwareIds) || !_cfg.GetCVar(CCVars.PirateInstallationBans);
        _installationChecks.Add(args.UserData, new InstallationCheck(connectionId, accountOnly));
    }

    private void OnInstallationReply(MsgPirateInstallation message)
    {
        if (!_installationChecks.TryGetValue(message.MsgChannel.UserData, out var check) || check.Reply == null)
            return;

        // The client cannot opt out of installation checks by changing the response flag.
        var report = new PirateInstallationReport(check.AccountOnly ? null : message.Id, message.Status, message.FirstAccountId);
        if (report.IsValidReply)
            check.Reply.TrySetResult(report);
    }

    internal async Task CheckInstallationAsync(ICommonSession session, CancellationToken cancel)
    {
        var channel = session.Channel;
        if (!_installationChecks.TryGetValue(channel.UserData, out var check))
            return;

        PirateInstallationReport report;
        try
        {
            check.Reply = new TaskCompletionSource<PirateInstallationReport>(TaskCreationOptions.RunContinuationsAsynchronously);
            channel.SendMessage(new MsgPirateInstallation { AccountOnly = check.AccountOnly });
            report = await check.Reply.Task.WaitAsync(TimeSpan.FromSeconds(30), cancel);
        }
        catch (TimeoutException)
        {
            channel.Disconnect(Loc.GetString("pirate-installation-timeout"));
            // Disconnect cancels the session token. Still record this attempt without a ban hit.
            await _db.CheckPirateInstallationAsync(check.ConnectionId, session.UserId,
                new PirateInstallationReport(Guid.Empty, FirstAccountStatus.Timeout, Guid.Empty));
            throw new OperationCanceledException("Installation check timed out.");
        }
        finally
        {
            _installationChecks.Remove(channel.UserData);
        }

        cancel.ThrowIfCancellationRequested();
        var result = await _db.CheckPirateInstallationAsync(check.ConnectionId, session.UserId, report, cancel);

        // Once the accepted report is saved, a quick disconnect must not suppress the alert.
        if (result.BanId == null && report.Status == FirstAccountStatus.Present)
            _entities.System<AdminInfoSystem>().Report(session, report.FirstAccountId,
                check.AccountOnly ? null : check.ConnectionId);

        cancel.ThrowIfCancellationRequested();

        if (result.BanId is { } id)
        {
            _sawmill.Info("Denied {UserId} on installation match for server ban #{BanId}", session.UserId, id);
            channel.Disconnect(Loc.GetString("pirate-installation-banned", ("id", id)));
            throw new OperationCanceledException("Installation matched an active server ban.");
        }

        if (result.IssuedId is { } token)
            channel.SendMessage(new MsgPirateInstallation { Id = token });
    }
}
