// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Administration;
using Content.Server.Administration.Managers;
using Content.Shared.Administration;
using Content.Shared.GameTicking;
using Robust.Shared.Enums;
using Robust.Shared.Network;
using Robust.Shared.Placement;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Administration.Systems;

/// <summary>Optional, server-side placement effects adapted from Moffstation.</summary>
public sealed class SpawnEffectSystem : EntitySystem
{
    [Dependency] private readonly ISharedPlayerManager _players = default!;
    [Dependency] private readonly IAdminManager _admins = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    // Keep the donor's command arguments, but never trigger arbitrary entities (e.g. EMP or smoke).
    internal const string Bluespace = "AdminInstantEffectBluespace";
    internal const string Redspace = "AdminInstantEffectRedspace";

    private static readonly TimeSpan FlashInterval = TimeSpan.FromMilliseconds(100);
    private readonly Dictionary<NetUserId, (EntProtoId Prototype, TimeSpan NextFlash)> _effects = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PlacementEntityEvent>(OnPlacement);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => _effects.Clear());
        _players.PlayerStatusChanged += OnPlayerStatusChanged;
        _admins.OnPermsChanged += OnPermsChanged;
    }

    public override void Shutdown()
    {
        _players.PlayerStatusChanged -= OnPlayerStatusChanged;
        _admins.OnPermsChanged -= OnPermsChanged;
        base.Shutdown();
    }

    internal bool TrySetEffect(NetUserId user, string? effect)
    {
        if (effect == null)
        {
            _effects.Remove(user);
            return true;
        }

        EntProtoId prototype;
        switch (effect)
        {
            case Bluespace:
                prototype = "PirateAdminSpawnBluespace";
                break;
            case Redspace:
                prototype = "PirateAdminSpawnRedspace";
                break;
            default:
                return false;
        }

        _effects[user] = (prototype, _effects.GetValueOrDefault(user).NextFlash);
        return true;
    }

    private void OnPlacement(PlacementEntityEvent ev)
    {
        // Robust raises this after a successful placement via the panel or the spawn command.
        if (ev.PlacementEventAction != PlacementEventAction.Create ||
            ev.PlacerNetUserId is not { } user ||
            !_effects.TryGetValue(user, out var effect) ||
            _timing.CurTime < effect.NextFlash)
            return;

        // Flash once at the first valid placement in the brush stroke.
        foreach (var (entity, coordinates) in ev.Entities)
        {
            if (TerminatingOrDeleted(entity) || EntityManager.IsQueuedForDeletion(entity))
                continue;

            _effects[user] = (effect.Prototype, _timing.CurTime + FlashInterval);
            SpawnAtPosition(effect.Prototype, coordinates);
            return;
        }
    }

    private void OnPlayerStatusChanged(object? sender, SessionStatusEventArgs args)
    {
        if (args.NewStatus == SessionStatus.Disconnected)
            _effects.Remove(args.Session.UserId);
    }

    private void OnPermsChanged(AdminPermsChangedEventArgs args)
    {
        if (!_admins.HasAdminFlag(args.Player, AdminFlags.Spawn))
            _effects.Remove(args.Player.UserId);
    }
}
