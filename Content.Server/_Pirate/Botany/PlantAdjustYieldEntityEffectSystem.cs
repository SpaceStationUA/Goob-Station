// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Botany.Components;
using Content.Shared._Pirate.Botany;
using Content.Shared.EntityEffects;

namespace Content.Server._Pirate.Botany;

// Pirate: plant state lives in the server-side tray in this fork.
public sealed partial class PlantAdjustYieldEntityEffectSystem : EntityEffectSystem<PlantHolderComponent, PlantAdjustYield>
{
    protected override void Effect(Entity<PlantHolderComponent> entity, ref EntityEffectEvent<PlantAdjustYield> args)
    {
        if (entity.Comp.Dead || entity.Comp.Seed is not { } seed)
            return;

        seed.Yield = Math.Max(1, seed.Yield + (int) args.Effect.Amount);
    }
}
