// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Projectiles;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Dynamics;
using Robust.Shared.Physics.Systems;

namespace Content.Shared._Pirate.Projectiles;

/// <summary>
/// Fast bullets can cross a mob or a wall between physics steps. Leave them at
/// the first missed overlap for the normal contact pass, including prediction,
/// collision vetoes, reflection and penetration. Never apply damage here.
/// </summary>
public sealed class ProjectileStepSystem : EntitySystem
{
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly RequireProjectileTargetSystem _targeting = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    // A standard bullet and a standing mob span at least 0.8 tiles together.
    private const float MinimumTravel = 0.8f;
    private const float SampleSpacing = 0.5f;
    private bool _collecting;
    private readonly Dictionary<EntityUid, EntityCoordinates> _moving = new();
    private readonly HashSet<FixtureProxy> _overlaps = new();
    private readonly HashSet<FixtureProxy> _checkedFixtures = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PhysicsUpdateBeforeSolveEvent>(BeforeSolve);
        SubscribeLocalEvent<ProjectileComponent, MoveEvent>(OnProjectileMove);
        SubscribeLocalEvent<PhysicsUpdateAfterSolveEvent>(AfterSolve);
    }

    private void BeforeSolve(ref PhysicsUpdateBeforeSolveEvent args)
    {
        _moving.Clear();
        _collecting = true;
    }

    private void OnProjectileMove(Entity<ProjectileComponent> ent, ref MoveEvent args)
    {
        // Use the movement physics already reports. No scan of stationary projectiles or ammo.
        if (!_collecting || ent.Comp.Weapon == null || ent.Comp.ProjectileSpent)
            return;

        if (!args.ParentChanged &&
            Vector2.DistanceSquared(args.OldPosition.Position, args.NewPosition.Position) <= MinimumTravel * MinimumTravel)
            return;

        // Traversing a grid can raise another move event in the same substep.
        _moving.TryAdd(ent.Owner, args.OldPosition);
    }

    private void AfterSolve(ref PhysicsUpdateAfterSolveEvent args)
    {
        _collecting = false;
        if (_moving.Count == 0)
            return;

        foreach (var (uid, start) in _moving)
        {
            if (TerminatingOrDeleted(uid) || !start.IsValid(EntityManager) ||
                !TryComp<ProjectileComponent>(uid, out var projectile) || projectile.ProjectileSpent ||
                !TryComp<PhysicsComponent>(uid, out var body) || !body.CanCollide || !body.Awake ||
                args.Prediction && !body.Predict ||
                !TryComp<FixturesComponent>(uid, out var fixtures) ||
                !fixtures.Fixtures.TryGetValue(SharedProjectileSystem.ProjectileFixture, out var fixture) ||
                fixture.Hard)
                continue;

            // Measure in the original parent's frame so a moving grid doesn't add to the shot.
            var from = _transform.ToMapCoordinates(start);
            var xform = Transform(uid);
            if (from.MapId != xform.MapID || from.MapId == MapId.Nullspace)
                continue;

            var pose = _physics.GetPhysicsTransform(uid, xform);
            var end = pose.Position;
            var distance = Vector2.Distance(from.Position, end);
            // Don't sweep across teleports or spend unbounded work on extreme velocities.
            if (distance <= MinimumTravel || distance > body.LinearVelocity.Length() * args.DeltaTime + SampleSpacing)
                continue;

            if (FindMissedContact(uid, projectile, fixture, from, pose, distance) is { } point)
                _transform.SetMapCoordinates((uid, xform), new MapCoordinates(point, from.MapId));
        }

        _overlaps.Clear();
        _checkedFixtures.Clear();
    }

    private Vector2? FindMissedContact(EntityUid uid, ProjectileComponent projectile, Fixture fixture,
        MapCoordinates start, Robust.Shared.Physics.Transform pose, float distance)
    {
        var query = new FixtureQueryArgs(new QueryFilter
        {
            MaskBits = fixture.CollisionMask,
            LayerBits = fixture.CollisionLayer,
        });

        var end = pose.Position;
        var steps = Math.Min(16, (int) MathF.Ceiling(distance / SampleSpacing));
        // At 20 TPS a pellet travels two tiles per step. For open space one bounds
        // query replaces three exact shape queries, without evaluating the shooter.
        if (steps > 2)
        {
            var bounds = fixture.Shape.ComputeAABB(pose, 0);
            var swept = bounds.Union(bounds.Translated(start.Position - end));
            _overlaps.Clear();
            _lookup.GetFixturesIntersecting(start.MapId, swept, _overlaps,
                new FixtureQueryArgs(query.Filter, Approximate: true));
            if (!HasCandidate(uid, projectile))
                return null;
        }

        var checkedEndpoints = false;
        for (var i = 1; i < steps; i++)
        {
            var point = Vector2.Lerp(start.Position, end, (float) i / steps);
            pose.Position = point;
            _overlaps.Clear();
            _lookup.GetFixturesIntersecting(start.MapId, fixture.Shape, pose, _overlaps, query);
            if (!HasCandidate(uid, projectile))
                continue;

            // Never hold a projectile on a contact that was already processed or vetoed.
            if (!checkedEndpoints)
            {
                _checkedFixtures.Clear();
                pose.Position = start.Position;
                _lookup.GetFixturesIntersecting(start.MapId, fixture.Shape, pose, _checkedFixtures, query);
                pose.Position = end;
                _lookup.GetFixturesIntersecting(start.MapId, fixture.Shape, pose, _checkedFixtures, query);
                checkedEndpoints = true;
            }

            // An untargeted table or prone mob must not shorten the flight.
            foreach (var proxy in _overlaps)
            {
                if (!_checkedFixtures.Add(proxy) || proxy.Entity == uid ||
                    projectile.IgnoredEntities.Contains(GetNetEntity(proxy.Entity)))
                    continue;

                if (TryComp<RequireProjectileTargetComponent>(proxy.Entity, out var required) &&
                    _targeting.ShouldPassThrough((proxy.Entity, required), uid))
                    continue;

                return point;
            }
        }

        return null;
    }

    private bool HasCandidate(EntityUid uid, ProjectileComponent projectile)
    {
        foreach (var proxy in _overlaps)
        {
            if (proxy.Entity != uid && !projectile.IgnoredEntities.Contains(GetNetEntity(proxy.Entity)))
                return true;
        }

        return false;
    }
}
