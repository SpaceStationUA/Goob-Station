// SPDX-License-Identifier: AGPL-3.0-or-later
// Player counts inspired by ADT. Use Pirate's lobby status, Goob queue and adminwho visibility.

using System.Threading;
using Content.Goobstation.Common.JoinQueue;
using Content.Server.Administration;
using Content.Server.Administration.Managers;
using Content.Server.EUI;
using Content.Server.GameTicking;
using Content.Shared._Pirate.Administration.PlayersDashboard;
using Content.Shared.Administration;
using Content.Shared.GameTicking;
using Content.Shared.Ghost;
using Robust.Server.Player;
using Robust.Shared.Enums;
using Timer = Robust.Shared.Timing.Timer;

namespace Content.Server._Pirate.Administration.PlayersDashboard;

public sealed class PlayersDashboardEui : BaseEui
{
    [Dependency] private readonly IAdminManager _admins = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly IJoinQueueManager _queue = default!;
    [Dependency] private readonly IEntityManager _entities = default!;

    private readonly CancellationTokenSource _refresh = new();

    public PlayersDashboardEui()
    {
        IoCManager.InjectDependencies(this);
    }

    public override void Opened()
    {
        _admins.OnPermsChanged += OnPermsChanged;
        StateDirty();
        Timer.SpawnRepeating(TimeSpan.FromSeconds(2), StateDirty, _refresh.Token);
    }

    public override void Closed()
    {
        _admins.OnPermsChanged -= OnPermsChanged;
        _refresh.Cancel();
        _refresh.Dispose();
    }

    private void OnPermsChanged(AdminPermsChangedEventArgs args)
    {
        if (args.Player == Player && !_admins.HasAdminFlag(Player, AdminFlags.Admin))
            Close();
    }

    public override PlayersDashboardState GetNewState()
    {
        var state = new PlayersDashboardState();
        if (!_admins.HasAdminFlag(Player, AdminFlags.Admin))
            return state;

        var canSeeStealth = _admins.HasAdminFlag(Player, AdminFlags.Stealth);
        var ticker = _entities.System<GameTicker>();
        state.Total = _players.PlayerCount;
        state.Queue = _queue.PlayerInQueueCount;
        foreach (var session in _players.Sessions)
        {
            var admin = _admins.GetAdminData(session);
            var visible = admin != null && (!admin.Stealth || canSeeStealth);
            if (visible)
                state.Admins++;

            if (session.Status != SessionStatus.InGame)
                continue;

            if (session.AttachedEntity is not { } uid)
            {
                if (ticker.PlayerGameStatuses.TryGetValue(session.UserId, out var status) &&
                    status != PlayerGameStatus.JoinedGame)
                    state.Lobby++;
                continue;
            }

            if (!_entities.HasComponent<GhostComponent>(uid))
                state.Playing++;
            else if (visible && _entities.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == GameTicker.AdminObserverPrototypeName.Id)
                state.AdminGhosts++;
            else
                state.Ghosts++;
        }

        return state;
    }
}
