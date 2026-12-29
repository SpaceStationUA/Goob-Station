// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.CCVar; //Goobstation - Crawling
using Content.Goobstation.Common.Projectiles;
using Content.Shared._DV.Abilities;
using Content.Shared.Damage.Components;
using Content.Shared.Projectiles;
using Content.Shared.Standing;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Containers;
using Robust.Shared.Physics.Components;
using Robust.Shared.Configuration; //Goobstation - Crawling
using Robust.Shared.Physics.Events;

namespace Content.Shared.Damage.Systems;

public sealed class RequireProjectileTargetSystem : EntitySystem
{
    [Dependency] private readonly SharedContainerSystem _container = default!;

    // Goobstation
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly IConfigurationManager _cfg = default!;

    private float _crawlHitzoneSize; //Goobstation

    public override void Initialize()
    {
        SubscribeLocalEvent<RequireProjectileTargetComponent, PreventCollideEvent>(PreventCollide);
        SubscribeLocalEvent<RequireProjectileTargetComponent, StoodEvent>(StandingBulletHit);
        SubscribeLocalEvent<RequireProjectileTargetComponent, DownedEvent>(LayingBulletPass);
        _cfg.OnValueChanged(GoobCVars.CrawlHitzoneSize, value => _crawlHitzoneSize = value, true); //Goobstation - Crawling
    }

    private void PreventCollide(Entity<RequireProjectileTargetComponent> ent, ref PreventCollideEvent args)
    {
        if (!args.Cancelled && ShouldPassThrough(ent, args.OtherEntity))
            args.Cancelled = true;
    }

    // Pirate: check only targeting rules before moving a fast projectile. Other collision
    // handlers, including random misses, must run once in the normal physics pass.
    internal bool ShouldPassThrough(Entity<RequireProjectileTargetComponent> ent, EntityUid other)
    {
        if (!ent.Comp.Active)
            return false;

        // Goob edit start
        if (TryComp(other, out TargetedProjectileComponent? targeted))
        {
            if (targeted.Target == null || targeted.Target == ent)
                return false;

            var ev = new ShouldTargetedProjectileCollideEvent(targeted.Target.Value);
            RaiseLocalEvent(ent, ev);
            if (ev.Handled)
                return false;
        }

        if (TryComp(other, out ProjectileComponent? projectile))
        {
            // Goob edit end

            // Prevents shooting out of while inside of crates
            var shooter = projectile.Shooter;
            if (!shooter.HasValue)
                return false;

            // Goobstation - Crawling
            if (TryComp<CrawlUnderObjectsComponent>(shooter, out var crawl) && crawl.Enabled)
                return false;

            if (TryComp(ent, out PhysicsComponent? physics) && physics.LinearVelocity.Length() > 2.5f) // Goobstation
                return false;

            // ProjectileGrenades delete the entity that's shooting the projectile,
            // so it's impossible to check if the entity is in a container
            if (TerminatingOrDeleted(shooter.Value))
                return false;

            if ((_transform.GetMapCoordinates(ent).Position - projectile.TargetCoordinates).Length() <= _crawlHitzoneSize) //Goobstation
                return false;

            return !_container.IsEntityOrParentInContainer(shooter.Value);
        }

        return false;
    }

    private void SetActive(Entity<RequireProjectileTargetComponent> ent, bool value)
    {
        if (ent.Comp.Active == value)
            return;

        ent.Comp.Active = value;
        Dirty(ent);
    }

    private void StandingBulletHit(Entity<RequireProjectileTargetComponent> ent, ref StoodEvent args)
    {
        SetActive(ent, false);
    }

    private void LayingBulletPass(Entity<RequireProjectileTargetComponent> ent, ref DownedEvent args)
    {
        SetActive(ent, true);
    }
}
