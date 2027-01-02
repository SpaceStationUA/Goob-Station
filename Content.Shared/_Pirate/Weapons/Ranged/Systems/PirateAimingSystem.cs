// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Trauma.Projectiles;
using Content.Shared.Projectiles;
using Robust.Shared.Physics;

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

        if (!HasHardFixture(target) ||
            projectile.ProjectileSpent ||
            projectile is { Weapon: null, OnlyCollideWhenShot: true })
            return;

        var netTarget = GetNetEntity(target);
        if (projectile.IgnoredEntities.Contains(netTarget))
            return;

        _transform.SetCoordinates(uid, Transform(target).Coordinates);
        _predictedProjectile.DoHit(uid, target);

        if (!projectile.ProjectileSpent && !projectile.IgnoredEntities.Contains(netTarget))
            return;

        if (!projectile.IgnoredEntities.Contains(netTarget))
        {
            projectile.IgnoredEntities.Add(netTarget);
            Dirty(uid, projectile);
        }
    }

    private bool HasHardFixture(EntityUid uid)
    {
        if (!TryComp<FixturesComponent>(uid, out var fixtures))
            return false;

        foreach (var fixture in fixtures.Fixtures.Values)
        {
            if (fixture.Hard)
                return true;
        }

        return false;
    }
}
