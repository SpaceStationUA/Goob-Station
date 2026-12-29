// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Trauma.Projectiles;
using Content.Shared.Projectiles;

namespace Content.Shared._Pirate.Weapons.Ranged.Systems;

public sealed class PirateAimingSystem : EntitySystem
{
    [Dependency] private readonly PredictedProjectileSystem _predictedProjectile = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    // Pirate: aimed shots at moving targets skip projectile travel and hit the target directly.
    public void DirectHitProjectile(EntityUid uid, EntityUid target, ProjectileComponent projectile)
    {
        if (TerminatingOrDeleted(uid) || TerminatingOrDeleted(target))
            return;

        _transform.SetCoordinates(uid, Transform(target).Coordinates);
        _predictedProjectile.DoHit(uid, target);

        var netTarget = GetNetEntity(target);
        if (!projectile.IgnoredEntities.Contains(netTarget))
        {
            projectile.IgnoredEntities.Add(netTarget);
            Dirty(uid, projectile);
        }
    }
}
