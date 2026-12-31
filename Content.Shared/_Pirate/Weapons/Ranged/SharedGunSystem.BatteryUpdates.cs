// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Power;
using Content.Shared.Power.Components;
using Content.Shared.Weapons.Ranged.Components;

namespace Content.Shared.Weapons.Ranged.Systems;

public abstract partial class SharedGunSystem
{
    // An early deadline after ejection or deletion costs one extra scan. Nothing retains the weapon.
    private TimeSpan _nextBatteryAmmoUpdate = TimeSpan.MaxValue;

    private void TrackBatteryUpdate(BatteryAmmoProviderComponent provider)
    {
        if (provider.NextUpdate is { } next && next < _nextBatteryAmmoUpdate)
            _nextBatteryAmmoUpdate = next;
    }

    private void OnBatteryAmmoUnpaused(Entity<BatteryAmmoProviderComponent> ent, ref EntityUnpausedEvent args)
    {
        // Paused providers were excluded from the scan. Shift the timer before scheduling it again.
        if (ent.Comp.NextUpdate == null)
            return;

        ent.Comp.NextUpdate += args.PausedTime;
        TrackBatteryUpdate(ent.Comp);
        Dirty(ent);
    }

    private void OnBatteryAmmoLimit(Entity<BatteryAmmoProviderComponent> ent, ref BatteryStateChangedEvent args)
    {
        if (args.NewState == BatteryState.Neither || ent.Comp.NextUpdate == null)
            return;

        // Constant rates do not emit ChargeChangedEvent on reaching a limit.
        // Re-read the rate so that a freshly emptied gun can immediately start charging.
        RefreshBatteryAmmo(ent);
    }
}
