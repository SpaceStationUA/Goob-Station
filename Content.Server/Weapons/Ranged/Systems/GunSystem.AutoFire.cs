// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Damage.Components;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Map;

namespace Content.Server.Weapons.Ranged.Systems;

public sealed partial class GunSystem
{
    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        /*
         * On server because client doesn't want to predict other's guns.
         */

        var curTime = Timing.CurTime;

        // Automatic firing without stopping if the AutoShootGunComponent component is exist and enabled
        var autoQuery = EntityQueryEnumerator<AutoShootGunComponent, GunComponent>();
        while (autoQuery.MoveNext(out var uid, out var autoShoot, out var gun))
        {
            if (!autoShoot.Enabled || gun.NextFire > curTime)
                continue;

            AttemptShoot((uid, gun));
        }

        var burstQuery = EntityQueryEnumerator<GunComponent>();
        while (burstQuery.MoveNext(out var uid, out var gun))
        {
            if (!gun.BurstActivated || gun.NextFire > curTime)
                continue;

            if (_autoShootQuery.HasComp(uid))
                continue;

            var parent = TransformSystem.GetParentUid(uid);
            if (_damageableQuery.HasComp(parent))
                AttemptShoot(parent, (uid, gun), gun.ShootCoordinates ?? new EntityCoordinates(uid, gun.DefaultDirection));
            else
                AttemptShoot((uid, gun));
        }
    }
}