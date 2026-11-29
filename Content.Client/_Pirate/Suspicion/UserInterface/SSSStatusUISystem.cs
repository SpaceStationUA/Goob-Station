// SPDX-FileCopyrightText: Suspicion on Space Station contributors
// SPDX-License-Identifier: AGPL-3.0-only

using Content.Shared._Pirate.Suspicion.SuspicionGameRule;
using Content.Shared._Pirate.Suspicion.SuspicionGameRule.Components;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared._Pirate.Suspicion;
using Content.Shared.Mobs.Components;
using Robust.Client.UserInterface;
using Robust.Shared.GameStates;
using Robust.Shared.Player;
using Timer = Robust.Shared.Timing.Timer;

namespace Content.Client._Pirate.Suspicion.UserInterface;

public sealed partial class SSSStatusUISystem : EntitySystem
{
    [Dependency] private readonly ISharedPlayerManager _playerManager = default!;

    [Dependency] private readonly IUserInterfaceManager _ui = default!;

    private bool _healthUpdatePending;
    private SSSStatusUIController Hud => _ui.GetUIController<SSSStatusUIController>();

    public event Action<Entity<DamageableComponent>>? OnPlayerDamageChanged;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeNetworkEvent<SuspicionHudClosed>(_ => Hud.ResetHud());
        SubscribeNetworkEvent<SuspicionRuleTimerUpdate>(ev => Hud.UpdateTimer(ev.EndTime));
        SubscribeNetworkEvent<SuspicionRulePreroundStarted>(ev => Hud.ShowRoundStatus(SuspicionGameState.Preparing, ev.PreroundEndTime));
        SubscribeNetworkEvent<SuspicionRuleUpdateRole>(ev => Hud.UpdateRole(ev));
        SubscribeNetworkEvent<SuspicionRulePlayerSpawn>(ev => Hud.ShowRoundStatus(ev.GameState, ev.EndTime));
        SubscribeLocalEvent<SuspicionPlayerComponent, DamageChangedEvent>(OnDamageChanged);
        SubscribeLocalEvent<MobStateComponent, AfterAutoHandleStateEvent>(OnMobStateReceived);
        SubscribeLocalEvent<SuspicionPlayerComponent, LocalPlayerAttachedEvent>(OnPlayerAttached);
    }

    private void OnDamageChanged(EntityUid uid, SuspicionPlayerComponent participant, DamageChangedEvent args)
        => QueueHealthUpdate(uid);

    private void OnMobStateReceived(Entity<MobStateComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        if (HasComp<SuspicionPlayerComponent>(ent))
            QueueHealthUpdate(ent);
    }

    private void OnPlayerAttached(Entity<SuspicionPlayerComponent> ent, ref LocalPlayerAttachedEvent args)
        => QueueHealthUpdate(ent);

    private void QueueHealthUpdate(EntityUid uid)
    {
        if (uid != _playerManager.LocalEntity || _healthUpdatePending)
            return;

        // The life state, damage and body parts may arrive together when a player is revived.
        _healthUpdatePending = true;
        Timer.Spawn(TimeSpan.Zero, () =>
        {
            _healthUpdatePending = false;
            if (_playerManager.LocalEntity is { } body && HasComp<SuspicionPlayerComponent>(body) &&
                TryComp<DamageableComponent>(body, out var health))
                OnPlayerDamageChanged?.Invoke((body, health));
        });
    }
}
