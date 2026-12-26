// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Shared.HisGrace;
using Content.Shared.Movement.Systems;

namespace Content.Pirate.Shared.HisGrace;

public sealed class HisGraceMovementSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<HisGraceUserComponent, RefreshMovementSpeedModifiersEvent>(OnModifierRefresh);
    }

    private void OnModifierRefresh(Entity<HisGraceUserComponent> user, ref RefreshMovementSpeedModifiersEvent args)
        => args.ModifySpeed(user.Comp.SpeedMultiplier);
}
