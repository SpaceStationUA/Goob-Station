// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Body.Systems;
using Content.Server.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Events;
using Content.Shared.Inventory;
using Content.Shared.Popups;
using Content.Shared.Projectiles;
using Content.Shared.Tag;
using Robust.Shared.Physics.Components;
using Robust.Shared.Timing;

namespace Content.Server.Chemistry.EntitySystems;

/// <summary>
/// System for handling injecting into an entity while a projectile is embedded.
/// </summary>
public sealed class SolutionInjectWhileEmbeddedSystem : EntitySystem
{
	[Dependency] private readonly IGameTiming _gameTiming = default!;
    [Dependency] private readonly BloodstreamSystem _bloodstream = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutionContainer = default!;
    [Dependency] private readonly TagSystem _tag = default!;

    private EntityQuery<PhysicsComponent> _physicsQuery;

    public override void Initialize()
    {
        base.Initialize();
        _physicsQuery = GetEntityQuery<PhysicsComponent>();
        SubscribeLocalEvent<SolutionInjectWhileEmbeddedComponent, MapInitEvent>(OnMapInit);
    }

    private void OnMapInit(Entity<SolutionInjectWhileEmbeddedComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.NextUpdate = _gameTiming.CurTime + ent.Comp.UpdateInterval;
    }

    public void BenchOld(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<SolutionInjectWhileEmbeddedComponent, EmbeddableProjectileComponent>();
        while (query.MoveNext(out var uid, out var injectComponent, out var projectileComponent))
        {
            if (_gameTiming.CurTime < injectComponent.NextUpdate)
                continue;

            injectComponent.NextUpdate += injectComponent.UpdateInterval;

            // <Goobstation> Goobstation - Shot syringes injecting over time
            if(projectileComponent.EmbeddedIntoUid == null) // check if we should reset state,
            {
                // Idle syringes already have no injections to reset; preserve the null (uncapped) reset path too.
                if (injectComponent.Injections is not 0 &&
                    _physicsQuery.TryGetComponent(uid, out var physics) &&
                    physics.BodyStatus != BodyStatus.InAir) // don't reset in-flight things
                    injectComponent.Injections = 0;
                continue;
            }

            if ((injectComponent.Injections ?? 0) >= injectComponent.MaxInjections)
                continue;

            var attemptEv = new InjectOverTimeAttemptEvent(projectileComponent.EmbeddedIntoUid.Value);
            RaiseLocalEvent(uid, ref attemptEv);
            if (attemptEv.Cancelled)
                continue;

            if (injectComponent.Injections != null)
                injectComponent.Injections += 1;
            // </Goobstation>

            var ev = new InjectOverTimeEvent(projectileComponent.EmbeddedIntoUid.Value);
            RaiseLocalEvent(uid, ref ev);

        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // Pirate: check projectile state only when another injection could occur.
        var now = _gameTiming.CurTime;
        var query = AllEntityQuery<SolutionInjectWhileEmbeddedComponent>();
        while (query.MoveNext(out var uid, out var injectComponent))
        {
            if (now < injectComponent.NextUpdate ||
                !TryComp<MetaDataComponent>(uid, out var meta) || meta.EntityPaused ||
                !TryComp<EmbeddableProjectileComponent>(uid, out var projectileComponent))
                continue;

            injectComponent.NextUpdate += injectComponent.UpdateInterval;

            // <Goobstation> Goobstation - Shot syringes injecting over time
            if(projectileComponent.EmbeddedIntoUid == null) // check if we should reset state,
            {
                // Idle syringes already have no injections to reset; preserve the null (uncapped) reset path too.
                if (injectComponent.Injections is not 0 &&
                    _physicsQuery.TryGetComponent(uid, out var physics) &&
                    physics.BodyStatus != BodyStatus.InAir) // don't reset in-flight things
                    injectComponent.Injections = 0;
                continue;
            }

            if ((injectComponent.Injections ?? 0) >= injectComponent.MaxInjections)
                continue;

            var attemptEv = new InjectOverTimeAttemptEvent(projectileComponent.EmbeddedIntoUid.Value);
            RaiseLocalEvent(uid, ref attemptEv);
            if (attemptEv.Cancelled)
                continue;

            if (injectComponent.Injections != null)
                injectComponent.Injections += 1;
            // </Goobstation>

            var ev = new InjectOverTimeEvent(projectileComponent.EmbeddedIntoUid.Value);
            RaiseLocalEvent(uid, ref ev);

        }
    }
}
