// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Pirate.GunGame.Components;
using Content.Server.GameTicking;
using Content.Server.Ghost;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Enums;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Server._Pirate.GunGame;

public sealed partial class GunGameRuleSystem
{
    [Dependency] private readonly MobStateSystem _mobState = default!;

    private void OnPlayerGhosted(EntityUid uid, GunGameTrackerComponent tracker, PlayerGhostedViaCommandEvent args)
    {
        if (tracker.Player != args.Player || tracker.DeathRecorded || GameTicker.CurrentPreset?.ID != PresetId ||
            GameTicker.RunLevel != GameRunLevel.InRound || ActiveRule is not { } rule || rule.Comp.Victor != null)
            return;

        _kills.ForfeitLife(uid, tracker.LastDamagingPlayer);
    }

    private void OnFighterDamaged(EntityUid uid, GunGameTrackerComponent tracker, DamageChangedEvent args)
    {
        if (tracker.DeathRecorded || !args.DamageIncreased ||
            !TryComp<GunGameTrackerComponent>(args.Origin, out var attacker) ||
            attacker.Player is not { } player || player == tracker.Player)
            return;

        tracker.LastDamagingPlayer = player;
    }

    private void QueueRespawn(Entity<GunGameTrackerComponent> victim, Entity<GunGameRuleComponent> rule)
    {
        if (victim.Comp.Player is not {} user || !rule.Comp.PlayerInfo.TryGetValue(user, out var player))
            return;

        var incapacitated = _mobState.IsSoftCritical(victim) || _mobState.IsCritical(victim);
        var delay = incapacitated ? TimeSpan.Zero : rule.Comp.RespawnDelay;
        player.PendingRespawn = (victim.Owner, Timing.CurTime + delay);
        if (delay > TimeSpan.Zero && _player.TryGetSessionById(user, out var session))
            _chat.DispatchServerMessage(session, Loc.GetString("rule-respawn-in-seconds", ("second", delay.TotalSeconds)));

        ScheduleOnce(delay, () => TryRespawn(rule, player));
    }

    private void OnSessionStatusChanged(object? sender, SessionStatusEventArgs args)
    {
        if (args.NewStatus != SessionStatus.InGame || ActiveRule is not {} rule ||
            !rule.Comp.PlayerInfo.TryGetValue(args.Session.UserId, out var player) ||
            player.PendingRespawn is not {} pending || pending.Due > Timing.CurTime)
            return;

        // Allow the ticker to finish attaching the reconnecting player's old body or observer.
        ScheduleOnce(TimeSpan.Zero, () => TryRespawn(rule, player));
    }

    private void TryRespawn(Entity<GunGameRuleComponent> rule, GunGamePlayerTrackingInfo player)
    {
        if (ActiveRule?.Owner != rule.Owner || GameTicker.RunLevel != GameRunLevel.InRound || rule.Comp.Victor != null ||
            player.PendingRespawn == null || player.Profile is not {} profile || !_player.TryGetSessionById(player.UserId, out var session) ||
            session.Status != SessionStatus.InGame || _stations.GetStations().FirstOrNull() is not {} station)
            return;

        SpawnFighter(rule, session, profile, station);
    }
}
