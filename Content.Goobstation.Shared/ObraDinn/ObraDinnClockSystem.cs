using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Rotation;
using Robust.Shared.Network;
using Robust.Shared.Spawners;
using Robust.Shared.Timing;

namespace Content.Goobstation.Shared.ObraDinn;

/// <summary>
/// Loads a death scene from a body and replays it near the original location.
/// </summary>
public sealed partial class ObraDinnClockSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly MobStateSystem _mobstate = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedHumanoidAppearanceSystem _humanoidAppearance = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly INetManager _net = default!;

    public override void Initialize()
    {
        base.Initialize();
        // Pirate: the server owns the snapshot and cooldown, even if the clock changes hands.
        if (_net.IsClient)
            return;

        SubscribeLocalEvent<ObraDinnClockComponent, UseInHandEvent>(OnUseInHand);
        SubscribeLocalEvent<ObraDinnClockComponent, AfterInteractEvent>(OnInteract);
    }

    private void OnUseInHand(Entity<ObraDinnClockComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled || _timing.CurTime < ent.Comp.Cooldown)
            return;

        args.Handled = true;
        ent.Comp.Cooldown = _timing.CurTime + ent.Comp.CooldownTime;

        if (ent.Comp.Location is not { } location)
        {
            _popup.PopupEntity(Loc.GetString("obradinn-activate-fail-case"), args.User, args.User);
            return;
        }

        var user = Transform(args.User);
        if (ent.Comp.Map != user.MapID)
        {
            _popup.PopupEntity(Loc.GetString("obradinn-activate-fail-map"), args.User, args.User);
            return;
        }

        // Pirate: a removed grid has no valid distance.
        if (!user.Coordinates.TryDistance(EntityManager, GetCoordinates(location), out var distance))
        {
            _popup.PopupEntity(Loc.GetString("obradinn-activate-fail-no-distance"), args.User, args.User);
            return;
        }

        if (distance > ent.Comp.DistanceFromCrimeScene)
        {
            var hint = distance > ent.Comp.CloseDistance
                ? Loc.GetString("obradinn-activate-fail-distance", ("distance", Math.Round(distance)))
                : Loc.GetString("obradinn-activate-close");
            _popup.PopupEntity(hint, args.User, args.User);
            return;
        }

        var minutes = (_timing.CurTime - ent.Comp.TimeOfDeath).TotalMinutes;
        var message = minutes switch
        {
            < 2.5 => Loc.GetString("obradinn-murder-recent"),
            > 90 => Loc.GetString("obradinn-murder-long-ago"),
            _ => Loc.GetString("obradinn-murder-time", ("minutes", (int)Math.Round(minutes / 5, MidpointRounding.AwayFromZero) * 5)),
        };
        _popup.PopupEntity(message, args.User, args.User);

        foreach (var witness in ent.Comp.Witnesses)
            SpawnEcho(witness, ent.Comp.Lifetime);

        ent.Comp.Location = null;
        ent.Comp.Map = null;
        ent.Comp.TimeOfDeath = default;
        ent.Comp.Witnesses.Clear();
        ent.Comp.Cooldown = _timing.CurTime + TimeSpan.FromSeconds(ent.Comp.Lifetime);
        Dirty(ent);
    }

    private void OnInteract(Entity<ObraDinnClockComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target || _timing.CurTime < ent.Comp.Cooldown)
            return;

        args.Handled = true;
        ent.Comp.Cooldown = _timing.CurTime + ent.Comp.CooldownTime;

        if (!TryComp<ObraDinnBodyComponent>(target, out var body) || !_mobstate.IsDead(target))
        {
            _popup.PopupEntity(Loc.GetString("obradinn-interact-fail-target"), args.User, args.User);
            return;
        }

        if (body.Location == null || body.Witnesses.Count == 0)
        {
            _popup.PopupEntity(Loc.GetString("obradinn-interact-fail-witness"), args.User, args.User);
            return;
        }

        ent.Comp.Location = body.Location;
        ent.Comp.Map = body.Map;
        ent.Comp.TimeOfDeath = body.TimeOfDeath;
        ent.Comp.Witnesses.Clear();
        ent.Comp.Witnesses.AddRange(body.Witnesses);

        _popup.PopupEntity(Loc.GetString("obradinn-interact-success"), args.User, args.User);
        Dirty(ent);
    }

    // Pirate: reproduce only the visuals. A full mob would spawn organs and trigger real death events.
    private void SpawnEcho(in ObraDinnWitness witness, float lifetime)
    {
        if (TerminatingOrDeleted(witness.Uid) || !witness.Loc.IsValid(EntityManager) ||
            MetaData(witness.Uid).EntityPrototype is not { } proto)
            return;

        var echo = SpawnAttachedTo("PirateObraDinnEcho", witness.Loc, rotation: witness.Rotation);
        var hologram = EnsureComp<ObraDinnHologramComponent>(echo);
        hologram.RealName = witness.Name;
        hologram.SpritePrototype = proto.ID;
        Dirty(echo, hologram);
        EnsureComp<TimedDespawnComponent>(echo).Lifetime = lifetime;

        if (witness.Markings != null && TryComp<HumanoidAppearanceComponent>(witness.Uid, out var source))
        {
            var appearance = EnsureComp<HumanoidAppearanceComponent>(echo);
            _humanoidAppearance.CloneAppearance(witness.Uid, echo, source, appearance);
            appearance.MarkingSet = new MarkingSet(witness.Markings);
        }

        _appearance.SetData(echo, MobStateVisuals.State, witness.MobState);
        if (witness.MobState != MobState.Alive && TryComp<RotationVisualsComponent>(witness.Uid, out var rotation))
        {
            EnsureComp<RotationVisualsComponent>(echo).HorizontalRotation = rotation.HorizontalRotation;
            _appearance.SetData(echo, RotationVisuals.RotationState, RotationState.Horizontal);
        }
    }
}
