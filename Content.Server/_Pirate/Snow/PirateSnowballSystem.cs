// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Funkystation.WallStains.Systems;
using Content.Shared._Pirate.Fluids;
using Content.Shared._Pirate.Snow;
using Content.Shared.Chemistry.Components;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Fluids;
using Content.Shared.Inventory;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Server._Pirate.Snow;

public sealed partial class PirateSnowballSystem : SharedPirateSnowballSystem
{
    private static readonly FixedPoint2 SplashVolume = FixedPoint2.New(4);

    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedPuddleSystem _puddle = default!;
    [Dependency] private WallStainSystem _walls = default!;

    protected override void OnBroken(Entity<PirateSnowballComponent> snowball, EntityUid? thrower)
    {
        if (!snowball.Comp.ReturnToThrower ||
            thrower is not { } user ||
            TerminatingOrDeleted(user) ||
            MetaData(snowball).EntityPrototype is not { } proto)
        {
            return;
        }

        // Server spawn: the new snowball reaches the thrower's hand one round trip after the hit.
        var replacement = SpawnAtPosition(proto.ID, Transform(user).Coordinates);
        _hands.PickupOrDrop(user, replacement, animate: false);
    }

    protected override void OnImpact(Entity<PirateSnowballComponent> snowball, EntityUid target, EntityUid? thrower, EntityCoordinates coords)
    {
        var snow = new Solution();
        snow.AddReagent(SnowSolutionChangedEvent.SnowReagent, SplashVolume);

        var source = thrower is { } user && !TerminatingOrDeleted(user) ? user : snowball.Owner;
        if (!_walls.TryApplyImpactStain(target, source, snow))
        {
            // Stain worn clothing through the normal spill event without sharing the snow with bare hands.
            var slots = SpilledOnEvent.DefaultTargetSlots & ~SlotFlags.GLOVES;
            var spill = new SpilledOnEvent(snowball, snow, slots);
            RaiseLocalEvent(target, spill);
        }

        if (snow.Volume > 0)
            _puddle.TrySpillAt(coords, snow, out _, sound: false);

        // The thrower's client already showed the splash when it predicted the hit.
        var filter = Filter.Pvs(target, entityManager: EntityManager).RemoveWhereAttachedEntity(e => e == thrower);
        RaiseNetworkEvent(new LiquidSplashEffectEvent(GetNetEntity(target), Color.White), filter);
    }
}
