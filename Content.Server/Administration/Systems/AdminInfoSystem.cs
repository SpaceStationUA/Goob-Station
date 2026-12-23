// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Threading;
using System.Threading.Tasks;
using Content.Server.Administration.Logs;
using Content.Server.Chat.Managers;
using Content.Server.Database;
using Content.Shared.Database;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server.Administration.Systems;

public sealed class AdminInfoSystem : EntitySystem
{
    [Dependency] private readonly IAdminLogManager _adminLog = default!;
    [Dependency] private readonly IChatManager _chatManager = default!;
    [Dependency] private readonly IPlayerLocator _locator = default!;
    [Dependency] private readonly IServerDbManager _db = default!;

    // Pirate: only a validated reply for the current connection reaches this system.
    // Neither the history query nor the optional auth lookup may block joining.
    internal void Report(ICommonSession session, Guid firstAccountId, int? connectionId, CancellationToken cancel)
    {
        if (connectionId is { } id)
            _ = ReportChangesAsync(session.Name, id);

        if (firstAccountId != session.UserId.UserId)
            _ = ReportMismatchAsync(session.Name, new NetUserId(firstAccountId), cancel);
    }

    private async Task ReportChangesAsync(string name, int connectionId)
    {
        try
        {
            // The accepted connection is already saved, so a quick disconnect should not hide it.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            if (!await _db.HasFrequentIdentityChangesAsync(connectionId, timeout.Token))
                return;

            _adminLog.Add(LogType.AdminMessage, LogImpact.High,
                $"{name} used 3 distinct HWIDs, installations and first accounts in 24h");
            _chatManager.SendAdminAlert(Loc.GetString("pirate-installation-changes", ("name", name)));
        }
        catch (Exception e)
        {
            Log.Warning("Could not check account history for {Name} ({Error})", name, e.GetType().Name);
        }
    }

    private async Task ReportMismatchAsync(string name, NetUserId firstAccount, CancellationToken cancel)
    {
        try
        {
            var main = await _locator.LookupIdAsync(firstAccount, cancel);
            if (main == null || cancel.IsCancellationRequested)
                return;

            _adminLog.Add(LogType.AdminMessage, LogImpact.High,
                $"{name} is attempting to connect with a userid from {main.Username}");
            _chatManager.SendAdminAlert($"{name} is attempting to connect with a userid from {main.Username}");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            // The session ended during the lookup.
        }
        catch (Exception e)
        {
            Log.Warning("Could not resolve the first account for {Name} ({Error})", name, e.GetType().Name);
        }
    }
}
