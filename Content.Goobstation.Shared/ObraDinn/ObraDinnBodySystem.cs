using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.IdentityManagement;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Robust.Shared.Maths;
using Robust.Shared.Timing;


namespace Content.Goobstation.Shared.ObraDinn;

/// <summary>
/// This handles storing the entitys near a player specie  on death
/// </summary>
public sealed partial class ObraDinnBodySystem : EntitySystem
{
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private IGameTiming _timing = default!;


    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ObraDinnBodyComponent, MobStateChangedEvent>(OnDeath);
    }

    private void OnDeath(Entity<ObraDinnBodyComponent> ent, ref MobStateChangedEvent args)
    {
        ent.Comp.Witnesses.Clear();
        ent.Comp.Location = null; // Pirate: only a death scene has a location.
        ent.Comp.Map = null;

        Dirty(ent);

        if (args.NewMobState != MobState.Dead || TerminatingOrDeleted(ent))
            return;

        var xform = Transform(ent.Owner);
        ent.Comp.Location = GetNetCoordinates(xform.Coordinates);
        ent.Comp.Map = xform.MapID;
        ent.Comp.TimeOfDeath = _timing.CurTime;

        var list = _lookup.GetEntitiesInRange(xform.Coordinates, ent.Comp.WitnessRange);

        foreach (var possibleWitness in list)
        {
            if(!TryComp<MobStateComponent>(possibleWitness, out var mobStateComponent) )
                continue;

            MarkingSet markings = new MarkingSet();
            // copy the markings to make sure the markings e.g. hair and beard at the time of death is stored
            if (TryComp<HumanoidAppearanceComponent>(possibleWitness, out var appearanceComponent))
                markings = new MarkingSet(appearanceComponent.MarkingSet);

            // Capture rotation at time of death for echo orientation
            var witnessXform = Transform(possibleWitness);
            Angle rotation = witnessXform.WorldRotation;

            ent.Comp.Witnesses.Add( new ObraDinnWitness( possibleWitness,
                Transform(possibleWitness).Coordinates,
                Identity.Name(possibleWitness,EntityManager,ent.Owner),
                mobStateComponent.CurrentState,
                markings,
                rotation
                ));
        }
        Dirty(ent);
    }
}
