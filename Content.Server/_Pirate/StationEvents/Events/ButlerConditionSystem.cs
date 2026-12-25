// SPDX-License-Identifier: AGPL-3.0-only
// Adapted from impstation/imp-station-14 #3992, #4392, #4444 (69675da37c).

using Content.Server.Body.Systems;
using Content.Server.Explosion.EntitySystems;
using Content.Server.Implants;
using Content.Server.Objectives.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Implants.Components;
using Content.Shared.Interaction.Events;
using Content.Shared.Inventory;
using Content.Shared.Mind;
using Content.Shared.Objectives.Components;
using Content.Shared.Popups;
using Content.Shared.Roles.Components;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._Pirate.StationEvents.Events;

[RegisterComponent]
public sealed partial class ButlerRoleComponent : BaseMindRoleComponent;

[RegisterComponent]
public sealed partial class ButlerConditionComponent : Component
{
    [DataField] public EntProtoId Package = "BoxButler";
    [DataField] public EntProtoId Implant = "ButlerBombImplant";
    [DataField] public SoundSpecifier TargetAudio = new SoundPathSpecifier("/Audio/_Pirate/Furniture/barbell/barbell_1.ogg");
}

[RegisterComponent]
public sealed partial class ButlerRemoteComponent : Component
{
    public EntityUid? EmployerMind;
    public EntityUid? ButlerMind;
    public EntityUid? Implant;
}

public sealed class ButlerConditionSystem : EntitySystem
{
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly BodySystem _body = default!;
    [Dependency] private readonly ExplosionSystem _explosion = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SubdermalImplantSystem _implants = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedMindSystem _mind = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedStorageSystem _storage = default!;
    [Dependency] private readonly TargetObjectiveSystem _target = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ButlerConditionComponent, ObjectiveAfterAssignEvent>(OnAfterAssign);
        SubscribeLocalEvent<ButlerRemoteComponent, UseInHandEvent>(OnUse);
    }

    private void OnAfterAssign(Entity<ButlerConditionComponent> ent, ref ObjectiveAfterAssignEvent args)
    {
        if (!_target.GetTarget(ent, out var employerMind) ||
            !TryComp<MindComponent>(employerMind, out var mind) ||
            mind.OwnedEntity is not { } employer ||
            args.Mind.OwnedEntity is not { } butler)
            return;

        var package = SpawnAtPosition(ent.Comp.Package, Transform(employer).Coordinates);
        foreach (var item in Comp<StorageComponent>(package).StoredItems.Keys)
        {
            if (!TryComp<ButlerRemoteComponent>(item, out var remote))
                continue;

            // Pirate: bind one implant directly. A shared autolink channel would detonate other butlers.
            remote.EmployerMind = employerMind;
            remote.ButlerMind = args.MindId;
            remote.Implant = _implants.AddImplant(butler, ent.Comp.Implant);
            break;
        }

        if (!_inventory.TryGetSlotEntity(employer, "back", out var bag) ||
            !HasComp<StorageComponent>(bag) ||
            !_storage.Insert(bag.Value, package, out _))
            _hands.TryPickup(employer, package);

        if (TryComp<ActorComponent>(employer, out var actor))
            _audio.PlayGlobal(ent.Comp.TargetAudio, actor.PlayerSession);

        _popup.PopupEntity(Loc.GetString("butler-spawn"), employer, employer, PopupType.Medium);
    }

    private void OnUse(Entity<ButlerRemoteComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        if (!_mind.TryGetMind(args.User, out var userMind, out _) || userMind != ent.Comp.EmployerMind)
        {
            _popup.PopupEntity(Loc.GetString("butler-remote-denied"), args.User, args.User);
            return;
        }

        if (ent.Comp.Implant is not { } implant ||
            !TryComp<SubdermalImplantComponent>(implant, out var bomb) ||
            bomb.ImplantedEntity is not { } butler ||
            !_mind.TryGetMind(butler, out var currentMind, out _) ||
            currentMind != ent.Comp.ButlerMind)
        {
            _popup.PopupEntity(Loc.GetString("butler-remote-disconnected"), args.User, args.User);
            return;
        }

        ent.Comp.Implant = null;
        _explosion.TriggerExplosive(implant, user: args.User);
        _body.GibBody(butler, gibOrgans: true);
    }
}
