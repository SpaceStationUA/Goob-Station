using Content.Shared.Body.Organ;
using Content.Shared.Humanoid;
using Content.Shared.IdentityManagement;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Rotation;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Goobstation.Shared.ObraDinn;

/// <summary>
/// Records nearby witnesses when a character dies.
/// </summary>
public sealed partial class ObraDinnBodySystem : EntitySystem
{
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();
        // Pirate: clients may not see all witnesses and never need to collect a scene.
        if (_net.IsServer)
            SubscribeLocalEvent<ObraDinnBodyComponent, MobStateChangedEvent>(OnDeath);
    }

    private void OnDeath(Entity<ObraDinnBodyComponent> ent, ref MobStateChangedEvent args)
    {
        if (TerminatingOrDeleted(ent))
            return;

        if (args.NewMobState != MobState.Dead)
        {
            if (ent.Comp.Location == null)
                return;

            ent.Comp.Witnesses.Clear();
            ent.Comp.Location = null;
            ent.Comp.Map = null;
            ent.Comp.TimeOfDeath = default;
            Dirty(ent);
            return;
        }

        var xform = Transform(ent);
        if (xform.MapID == MapId.Nullspace)
            return;

        var scene = _transform.GetMoverCoordinates(ent, xform);
        ent.Comp.Location = GetNetCoordinates(scene);
        ent.Comp.Map = xform.MapID;
        ent.Comp.TimeOfDeath = _timing.CurTime;
        ent.Comp.Witnesses.Clear();

        // Pirate: skip inventories and body contents, but always include the victim.
        var witnesses = _lookup.GetEntitiesInRange<MobStateComponent>(scene, ent.Comp.WitnessRange, LookupFlags.Uncontained);
        witnesses.Add((ent.Owner, args.Component));
        foreach (var (uid, state) in witnesses)
        {
            // Detached Doll organs also have MobState.
            if (HasComp<OrganComponent>(uid) || TerminatingOrDeleted(uid) ||
                MetaData(uid).EntityPrototype is not { } prototype)
                continue;

            var witness = Transform(uid);
            var location = _transform.GetMoverCoordinates(uid, witness);
            var rotation = witness.ParentUid == location.EntityId
                ? witness.LocalRotation
                : _transform.GetWorldRotation(witness) - _transform.GetWorldRotation(location.EntityId);
            ent.Comp.Witnesses.Add(new ObraDinnWitness(
                prototype.ID,
                location,
                rotation,
                Identity.Name(uid, EntityManager, ent.Owner),
                state.CurrentState,
                state.CurrentState != MobState.Alive && TryComp<RotationVisualsComponent>(uid, out var visuals)
                    ? visuals.HorizontalRotation
                    : null,
                TryComp<HumanoidAppearanceComponent>(uid, out var appearance)
                    ? new ObraDinnAppearance(appearance)
                    : null));
        }

        Dirty(ent);
    }
}
