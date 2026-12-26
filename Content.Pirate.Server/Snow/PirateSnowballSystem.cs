// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Server.Stains;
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

namespace Content.Pirate.Server.Snow;

public sealed partial class PirateSnowballSystem : SharedPirateSnowballSystem
{
    private static readonly FixedPoint2 SplashVolume = FixedPoint2.New(4);

    [Dependency] private StainSystem _stains = default!;
    [Dependency] private InventorySystem _inventory = default!;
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

    private void StainClothes(EntityUid target, Solution snow)
    {
        // A snowball hits exposed clothing, never the wearer's bare hands.
        if (!_inventory.TryGetContainerSlotEnumerator(target, out var slots,
                SlotFlags.OUTERCLOTHING | SlotFlags.INNERCLOTHING | SlotFlags.HEAD | SlotFlags.MASK))
        {
            if (_stains.Stain(target, snow, snow.Volume.Float()))
                snow.RemoveAllSolution();
            return;
        }

        var worn = new List<EntityUid>();
        var covered = _inventory.TryGetSlotEntity(target, "outerClothing", out _);
        while (slots.NextItem(out var item, out var slot))
        {
            if (!covered || slot.Name != "jumpsuit")
                worn.Add(item);
        }

        for (var i = 0; i < worn.Count; i++)
        {
            var amount = snow.Volume / (worn.Count - i);
            if (_stains.Stain(worn[i], snow, amount.Float()))
                snow.SplitSolution(amount);
        }
    }

    protected override void OnImpact(Entity<PirateSnowballComponent> snowball, EntityUid target, EntityUid? thrower, EntityCoordinates coords)
    {
        var snow = new Solution();
        snow.AddReagent(SnowSolutionChangedEvent.SnowReagent, SplashVolume);

        var source = thrower is { } user && !TerminatingOrDeleted(user) ? user : snowball.Owner;
        if (!_walls.TryApplyImpactStain(target, source, snow))
            StainClothes(target, snow);

        if (snow.Volume > 0)
            _puddle.TrySpillAt(coords, snow, out _, sound: false);

        // The thrower's client already showed the splash when it predicted the hit.
        var filter = Filter.Pvs(target, entityManager: EntityManager).RemoveWhereAttachedEntity(e => e == thrower);
        RaiseNetworkEvent(new LiquidSplashEffectEvent(GetNetEntity(target), Color.White), filter);
    }
}
