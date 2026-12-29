// SPDX-License-Identifier: AGPL-3.0-only
// Ported from AdventureTimeSS14/space_station_ADT#3847.

using Content.Server.Atmos.EntitySystems;
using Content.Shared._Pirate.FlamingDrinks;
using Content.Shared.Atmos.Components;

namespace Content.Server._Pirate.FlamingDrinks;

public sealed class ADTFlamingDrinkSystem : SharedADTFlamingDrinkSystem
{
    [Dependency] private readonly FlammableSystem _flammable = default!;

    protected override void IgniteUser(Entity<ADTFlamingDrinkComponent> ent, EntityUid user)
    {
        if (!TryComp<FlammableComponent>(user, out var flammable))
            return;

        _flammable.AdjustFireStacks(user, ent.Comp.ClumsyFireStacks, flammable);
        _flammable.Ignite(user, ent, flammable);
    }
}
