// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client.Weapons.Ranged.Systems;
using Content.Shared._Pirate.Weapons.Ranged.Components;

namespace Content.Client._Pirate.Weapons.Ranged;

public sealed class SwitchableBasicEntityAmmoSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SwitchableBasicEntityAmmoComponent, GunSystem.UpdateAmmoCounterEvent>(OnAmmoUpdate);
    }

    private void OnAmmoUpdate(Entity<SwitchableBasicEntityAmmoComponent> ent,
        ref GunSystem.UpdateAmmoCounterEvent args)
    {
        if (args.Control is not GunSystem.DefaultStatusControl control)
            return;

        if (ent.Comp.CurrentMode < 0 || ent.Comp.CurrentMode >= ent.Comp.Modes.Count)
            return;

        if (ent.Comp.CurrentMode >= ent.Comp.Counts.Count)
            return;

        control.Update(ent.Comp.Counts[ent.Comp.CurrentMode], ent.Comp.Modes[ent.Comp.CurrentMode].Capacity);
    }
}
