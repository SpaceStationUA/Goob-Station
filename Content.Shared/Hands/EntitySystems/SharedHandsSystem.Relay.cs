// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Atmos;
using Content.Shared._Pirate.Weapons.Ranged.Events; // Pirate: katana
using Content.Shared.Camera;
using Content.Shared.Hands.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Wieldable;

// Goobstation using
using Content.Shared._Shitmed.Surgery;
using Content.Shared.Cuffs;
using Content.Shared.Heretic;
using Content.Shared.Inventory.Events;
using Content.Shared.Overlays;

namespace Content.Shared.Hands.EntitySystems;

public abstract partial class SharedHandsSystem
{
    private void InitializeRelay()
    {
        SubscribeLocalEvent<HandsComponent, GetEyeOffsetRelayedEvent>(RelayEvent);
        SubscribeLocalEvent<HandsComponent, GetEyePvsScaleRelayedEvent>(RelayEvent);
        SubscribeLocalEvent<HandsComponent, RefreshMovementSpeedModifiersEvent>(RelayEvent);
        SubscribeLocalEvent<HandsComponent, CheckMagicItemEvent>(RelayEvent); // goob edit - heretics
        SubscribeLocalEvent<HandsComponent, SurgerySanitizationEvent>(RelayEvent); // goob edit - heretics
        SubscribeLocalEvent<HandsComponent, SurgeryPainEvent>(RelayEvent); // goob edit - heretics
        SubscribeLocalEvent<HandsComponent, SurgeryIgnorePreviousStepsEvent>(RelayEvent); // goob edit - heretics

        // By-ref events.
        SubscribeLocalEvent<HandsComponent, ExtinguishEvent>(RefRelayEvent);
        SubscribeLocalEvent<HandsComponent, ProjectileReflectAttemptEvent>(RefRelayEvent);
        SubscribeLocalEvent<HandsComponent, HitScanReflectAttemptEvent>(RefRelayEvent);
        SubscribeLocalEvent<HandsComponent, HitScanBlockAttemptEvent>(RefRelayEvent); // Pirate: katana
        SubscribeLocalEvent<HandsComponent, WieldAttemptEvent>(RefRelayEvent);
        SubscribeLocalEvent<HandsComponent, UnwieldAttemptEvent>(RefRelayEvent);
        SubscribeLocalEvent<HandsComponent, TargetHandcuffedEvent>(RefRelayEvent);

        SubscribeLocalEvent<HandsComponent, RefreshEquipmentHudEvent<ShowHealthBarsComponent>>(RefRelayEvent); // goob edit - heretics
        SubscribeLocalEvent<HandsComponent, RefreshEquipmentHudEvent<ShowHealthIconsComponent>>(RefRelayEvent); // goob edit - heretics
    }

    private void RelayEvent<T>(Entity<HandsComponent> entity, ref T args) where T : EntityEventArgs
    {
        CoreRelayEvent(entity, ref args, false);
    }

    private void RefRelayEvent<T>(Entity<HandsComponent> entity, ref T args)
    {
        CoreRelayEvent(entity, ref args, true);
    }

    private bool TryGetHeldItemFast(EntityUid owner, HandsComponent hands, string? handId, out EntityUid held)
    {
        held = default;
        if (handId == null || !hands.Hands.ContainsKey(handId))
            return false;

        if (!ContainerSystem.TryGetContainer(owner, handId, out var container))
            return false;

        var contained = container.ContainedEntities;
        if (contained.Count == 0)
            return false;

        held = contained[0];
        return true;
    }

    private void CoreRelayEvent<T>(Entity<HandsComponent> entity, ref T args, bool copyBack)
    {
        var hands = entity.Comp;
        var activeHand = hands.ActiveHandId;
        var hasActiveHeld = TryGetHeldItemFast(entity.Owner, hands, activeHand, out var activeHeld);
        var hasHeld = hasActiveHeld;

        if (!hasHeld)
        {
            var sorted = hands.SortedHands;
            for (var i = 0; i < sorted.Count; i++)
            {
                var hand = sorted[i];
                if (hand == activeHand)
                    continue;

                if (!TryGetHeldItemFast(entity.Owner, hands, hand, out _))
                    continue;

                hasHeld = true;
                break;
            }
        }

        if (!hasHeld)
            return;

        var ev = new HeldRelayedEvent<T>(entity.Owner, args);

        if (hasActiveHeld)
            RaiseLocalEvent(activeHeld, ref ev);

        var sortedHands = hands.SortedHands;
        for (var i = 0; i < sortedHands.Count; i++)
        {
            var hand = sortedHands[i];
            if (hand == activeHand)
                continue;

            if (!TryGetHeldItemFast(entity.Owner, hands, hand, out var held))
                continue;

            RaiseLocalEvent(held, ref ev);
        }

        if (copyBack)
            args = ev.Args;
    }
}
