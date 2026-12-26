// SPDX-FileCopyrightText: 2026 TehFlaminTaco, Delta-V contributors
// SPDX-License-Identifier: AGPL-3.0-only

using Content.Shared.Projectiles;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Pirate.Shared.Skia;

/// <summary>
/// Can walk through darkness freely.
/// </summary>
public sealed partial class SharedShadowWalkSystem : EntitySystem
{
    [Dependency] private readonly SharedBroadphaseSystem _broadphase = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly SharedSkiaLightReactiveSystem _lightReactive = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    /// <summary>
    /// How far outside a tagged object's AABB the walker's centre must be before the object is untagged (and so becomes solid again on the next collision).
    /// At least the walker's collision radius, so an object is never made solid while it still overlaps the walker.
    /// </summary>
    private const float UnstickMargin = 0.45f;

    /// <summary>
    /// Extra clearance for movable objects so they cannot pin the walker against a wall.
    /// </summary>
    private const float MovableUnstickMargin = 1f;

    private EntityQuery<SkiaLightLevelHealthComponent> _lightHealthQuery;
    private EntityQuery<PhysicsComponent> _physicsQuery;
    private EntityQuery<ProjectileComponent> _projectileQuery;

    private readonly List<EntityUid> _toRemove = [];

    public override void Initialize()
    {
        base.Initialize();

        _lightHealthQuery = GetEntityQuery<SkiaLightLevelHealthComponent>();
        _physicsQuery = GetEntityQuery<PhysicsComponent>();
        _projectileQuery = GetEntityQuery<ProjectileComponent>();

        SubscribeLocalEvent<ShadowWalkerComponent, PreventCollideEvent>(OnPreventCollide);
    }

    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<ShadowWalkerComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            // Recheck a contact already pushing against a wall when the lights go out.
            if (_net.IsServer && (comp.LastLightSample is not { } last || _timing.CurTime - last >= TimeSpan.FromSeconds(0.1)))
                SampleLight(uid, comp);

            if (comp.InDarkness != comp.WasDark)
            {
                comp.WasDark = comp.InDarkness;
                if (comp.InDarkness && TryComp<FixturesComponent>(uid, out var fixtures))
                {
                    // Preserve existing sensor contacts (e.g. portal exits).
                    foreach (var fixture in fixtures.Fixtures.Values)
                    {
                        if (fixture.Hard)
                            _broadphase.Refilter(uid, fixture);
                    }
                }
            }

            if (comp.PassableEntities.Count == 0)
                continue;

            var worldPos = _transform.GetWorldPosition(uid);

            _toRemove.Clear();
            foreach (var other in comp.PassableEntities)
            {
                // Untag anything we've deleted or fully walked clear of; the next collision with it will re-check the light level from scratch.
                if (Deleted(other))
                {
                    _toRemove.Add(other);
                    continue;
                }

                var margin = UnstickMargin;
                if (_physicsQuery.TryComp(other, out var body) && body.BodyType != BodyType.Static)
                    margin += MovableUnstickMargin;

                if (!_lookup.GetWorldAABB(other).Enlarged(margin).Contains(worldPos))
                    _toRemove.Add(other);
            }

            if (_toRemove.Count > 0)
            {
                foreach (var other in _toRemove)
                    comp.PassableEntities.Remove(other);
                Dirty(uid, comp);
            }
        }
    }

    private void SampleLight(EntityUid uid, ShadowWalkerComponent comp)
    {
        // The walker can move across a light boundary between physics substeps of one tick.
        if (comp.LastLightSample == _timing.CurTime && comp.LastPhysicsStep == _physics.EffectiveCurTime)
            return;

        comp.LastLightSample = _timing.CurTime;
        comp.LastPhysicsStep = _physics.EffectiveCurTime;
        var threshold = _lightHealthQuery.TryComp(uid, out var health) ? health.DarkThreshold : comp.DarkThreshold;
        var dark = _lightReactive.GetLightLevelForPoint(uid) < threshold;
        if (comp.InDarkness == dark)
            return;

        comp.InDarkness = dark;
        Dirty(uid, comp);
    }

    private void OnPreventCollide(Entity<ShadowWalkerComponent> ent, ref PreventCollideEvent args)
    {
        if (args.Cancelled)
            return;

        // Only phase through hard blockers; sensor fixtures must keep triggering.
        if (!args.OurFixture.Hard || !args.OtherFixture.Hard)
            return;

        // Already phasing through this one: keep it passable until we've left it (pruned in
        // Update), so a light change mid-overlap can never trap us inside it.
        if (ent.Comp.PassableEntities.Contains(args.OtherEntity))
        {
            args.Cancelled = true;
            return;
        }

        if (!CanPhaseThrough(args.OtherEntity, args.OtherBody))
            return;

        // A fresh collision: only phase if the walker itself is currently in darkness.
        if (_net.IsServer)
            SampleLight(ent.Owner, ent.Comp);

        if (!ent.Comp.InDarkness)
            return;

        args.Cancelled = true;
        ent.Comp.PassableEntities.Add(args.OtherEntity);
        Dirty(ent);
    }

    private bool CanPhaseThrough(EntityUid other, PhysicsComponent otherBody)
    {
        if (otherBody.BodyType == BodyType.KinematicController)
            return false;
        // Bullets never pass or hit based on collision timing.
        if (_projectileQuery.HasComp(other))
            return false;

        return true;
    }
}
