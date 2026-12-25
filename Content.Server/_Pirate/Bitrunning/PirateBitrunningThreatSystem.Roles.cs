// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.Body;
using Content.Goobstation.Shared.MartialArts;
using Content.Goobstation.Shared.MartialArts.Components;
using Content.Goobstation.Shared.Projectiles;
using Content.Server.Ghost;
using Content.Server.Ghost.Roles.Components;
using Content.Server.Mind;
using Content.Server.Station.Systems;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Ghost;
using Content.Shared.Mind;
using Content.Shared.Item;
using Content.Shared.Mobs;
using Content.Shared.Movement.Pulling.Events;
using Content.Shared.NPC.Systems;
using Content.Shared.Polymorph;
using Content.Shared.Roles;
using Robust.Shared.Map;
using Robust.Shared.Physics.Events;

namespace Content.Server._Pirate.Bitrunning;

[RegisterComponent, UnsavedComponent]
public sealed partial class PirateBitrunningTemporaryMindComponent : Component;

[RegisterComponent]
public sealed partial class PirateBitrunningObjectiveKeyComponent : Component;

public sealed partial class PirateBitrunningThreatSystem
{
    [Dependency] private readonly SharedRoleSystem _mindRoles = default!;
    [Dependency] private readonly MindSystem _mind = default!;
    [Dependency] private readonly GhostSystem _ghost = default!;
    [Dependency] private readonly StationSpawningSystem _stationSpawning = default!;
    [Dependency] private readonly NpcFactionSystem _factions = default!;
    [Dependency] private readonly MetaDataSystem _metadata = default!;
    [Dependency] private readonly SharedMartialArtsSystem _martialArts = default!;

    private void InitializeActors()
    {
        SubscribeLocalEvent<PirateBitrunningThreatActorComponent, EntityTerminatingEvent>(OnTerminating,
            before: [typeof(MindSystem)]);
        SubscribeLocalEvent<PirateBitrunningThreatActorComponent, MobStateChangedEvent>(OnStateChanged);
        SubscribeLocalEvent<PirateBitrunningThreatActorComponent, BeforeBrainRemovedEvent>(OnBrainRemoved);
        SubscribeLocalEvent<PirateBitrunningThreatActorComponent, BeforeBrainAddedEvent>(OnBrainAdded);
        SubscribeLocalEvent<PirateBitrunningThreatActorComponent, PickupAttemptEvent>(OnPickupAttempt);
        SubscribeLocalEvent<PirateBitrunningThreatActorComponent, PullAttemptEvent>(OnPull);
        SubscribeLocalEvent<PirateBitrunningThreatActorComponent, PreventCollideEvent>(OnCollide);
        SubscribeLocalEvent<PirateBitrunningThreatActorComponent, PolymorphedEvent>(OnPolymorph);
        SubscribeLocalEvent<GhostAttemptHandleEvent>(OnGhostAttempt);
    }

    private void OnTakeRole(Entity<PirateBitrunningThreatOfferComponent> ent, ref TakeGhostRoleEvent args)
    {
        var player = args.Player;
        if (args.Cancelled || args.TookRole || !_offers.Contains(ent.Owner) || !Active() ||
            !ValidOffer(ent.Owner, ent.Comp) || MetaData(ent).EntityPaused ||
            !TryComp<GhostRoleComponent>(ent, out var role) || role.Taken ||
            player.AttachedEntity is not { } observer || !Available(observer) ||
            !TryComp<GhostComponent>(observer, out var ghost) || !ghost.CanTakeGhostRoles ||
            !_mind.TryGetMind(player.UserId, out var oldId, out var previous) || previous.CurrentEntity != observer)
            return;

        var helper = ent.Comp.Role == PirateBitrunningThreatRole.Helper;
        if (helper && !RequestRetry(checkOnly: false))
            return;

        _offers.Remove(ent.Owner);
        _roles.UnregisterGhostRole((ent.Owner, role));
        var target = ent.Comp.Target;
        var mob = ent.Comp.Role == PirateBitrunningThreatRole.DomainActor
            ? target
            : CreateMob(ent.Comp.Role, Transform(ent.Comp.Caller).Coordinates);

        // Keep the old mind, including any claim on a revivable body. The ordinary ghost takeover
        // wipes that mind and is therefore unsuitable for temporary roles.
        var temporary = _mind.CreateMind(player.UserId, MetaData(mob).EntityName);
        // MindAdded is raised before PolymorphedEvent can move the actor component to a new body.
        AddComp<PirateBitrunningTemporaryMindComponent>(temporary.Owner);
        if (previous.VisitingEntity == observer)
            _mind.UnVisit(oldId.Value, previous);
        else
            _mind.TransferTo(oldId.Value, null, createGhost: false, mind: previous);

        var actor = EnsureComp<PirateBitrunningThreatActorComponent>(mob);
        actor.Role = ent.Comp.Role;
        actor.TemporaryMind = temporary.Owner;
        actor.PreviousMind = oldId.Value;
        actor.User = player.UserId;
        _actors.Add(mob);
        _mind.TransferTo(temporary.Owner, mob, mind: temporary.Comp);
        _mindRoles.MindAddRoles(temporary.Owner, role.MindRoles, temporary.Comp);
        args.TookRole = true;
        WakeDomain();

        if (helper)
            Consume(target, ent.Comp.Caller, "pirate-bitrunner-support-success");
        else if (actor.Glitch)
        {
            _factions.ClearFactions(mob);
            SpawnedThreats++;
            QueueDel(target);
            var sessions = EntityQueryEnumerator<PirateBitrunningSessionComponent>();
            while (sessions.MoveNext(out _, out var session))
            {
                if (session.Console == _console && !session.Ending)
                    Notify(session.Avatar, "pirate-bitrunner-threat-detected");
            }
            if (Jailbroken())
                Notify(mob, "pirate-bitrunner-threat-jailbreak");
        }

        if (mob != ent.Owner)
            QueueDel(ent.Owner);
    }

    private EntityUid CreateMob(PirateBitrunningThreatRole role, EntityCoordinates coordinates)
    {
        if (role == PirateBitrunningThreatRole.Netguardian)
            return SpawnAttachedTo("PirateBitrunningNetguardian", coordinates);

        var mob = _stationSpawning.SpawnPlayerMob(coordinates, null, null, null);
        var gear = role == PirateBitrunningThreatRole.CyberTac
            ? "PirateBitrunningCyberTacGear"
            : "PirateBitrunningCyberPoliceGear";
        if (role == PirateBitrunningThreatRole.Helper)
        {
            EnsureComp<PirateBitrunningCombatantComponent>(mob);
            if (_domain is "psyker_shuffle" or "psyker_zombies")
                EnsureComp<PirateBitrunningEcholocationComponent>(mob);
            foreach (var domain in PirateQuantumConsoleDomainState.Domains)
            {
                if (domain.Id != _domain)
                    continue;

                gear = domain.Gear;
                break;
            }
        }

        _stationSpawning.EquipStartingGear(mob, gear);
        var name = role switch
        {
            PirateBitrunningThreatRole.CyberTac => "pirate-bitrunner-threat-tac",
            PirateBitrunningThreatRole.CyberPolice => "pirate-bitrunner-threat-police",
            _ => "pirate-bitrunner-support-role",
        };
        _metadata.SetEntityName(mob, Loc.GetString(name));
        if (role == PirateBitrunningThreatRole.CyberPolice)
        {
            var scroll = EnsureComp<GrantSleepingCarpComponent>(mob);
            if (_martialArts.TryGrantMartialArt(mob, scroll, confirmSwap: false))
            {
                var dodge = EnsureComp<AutoDodgeComponent>(mob);
                dodge.DodgeMelee = false;
                Dirty(mob, dodge);
            }

            RemComp<GrantSleepingCarpComponent>(mob);
        }

        return mob;
    }

    private bool Controlled(EntityUid uid, PirateBitrunningThreatActorComponent actor)
        => TryComp<MindComponent>(actor.TemporaryMind, out var mind) && mind.UserId == actor.User &&
           mind.OwnedEntity == uid && !mind.IsVisitingEntity;

    internal bool IsActiveHelper(EntityUid uid)
        => _actors.Contains(uid) && TryComp<PirateBitrunningThreatActorComponent>(uid, out var actor) &&
           actor.Role == PirateBitrunningThreatRole.Helper && Controlled(uid, actor);

    private void ReturnPlayer(EntityUid uid)
    {
        if (!_actors.Remove(uid) || !TryComp<PirateBitrunningThreatActorComponent>(uid, out var actor))
            return;

        // Never steal the session after an admin transfer or a permanent escape.
        if (_mind.TryGetMind(actor.User, out var currentId, out var current) &&
            currentId == actor.TemporaryMind && current.OwnedEntity == uid)
        {
            if (TryComp<MindComponent>(actor.PreviousMind, out var previous) && previous.UserId == null &&
                Available(actor.PreviousMind))
            {
                _mind.WipeMind(actor.TemporaryMind, current);
                if (!HasComp<GhostComponent>(previous.CurrentEntity))
                {
                    var canReturn = previous.OwnedEntity is { } body && Available(body);
                    EntityCoordinates? position = Available(_console) ? Transform(_console).Coordinates : null;
                    _ghost.SpawnGhost((actor.PreviousMind, previous), position, canReturn);
                }

                _mind.SetUserId(actor.PreviousMind, actor.User, previous);
                QueueDel(actor.TemporaryMind);
            }
            else
                _ghost.SpawnGhost((actor.TemporaryMind, current));
        }

        if (Available(actor.TemporaryMind))
            RemComp<PirateBitrunningTemporaryMindComponent>(actor.TemporaryMind);

        if (!Available(uid))
            return;

        // Scenario actors remain ordinary NPCs. In particular, island brawl counts their deaths.
        if (actor.Role == PirateBitrunningThreatRole.DomainActor && InDomain(uid))
            RemCompDeferred<PirateBitrunningThreatActorComponent>(uid);
        else if (!_mind.TryGetMind(uid, out _, out _))
            QueueDel(uid);
    }

    private void OnPolymorph(Entity<PirateBitrunningThreatActorComponent> ent, ref PolymorphedEvent args)
    {
        if (ent.Owner != args.OldEntity || !Controlled(args.NewEntity, ent.Comp) || !_actors.Remove(ent.Owner))
            return;

        if (RemComp<PirateBitrunningCombatantComponent>(ent.Owner))
            EnsureComp<PirateBitrunningCombatantComponent>(args.NewEntity);
        if (RemComp<PirateBitrunningEcholocationComponent>(ent.Owner))
            EnsureComp<PirateBitrunningEcholocationComponent>(args.NewEntity);
        _actors.Add(args.NewEntity);
        var moved = EnsureComp<PirateBitrunningThreatActorComponent>(args.NewEntity);
        moved.Role = ent.Comp.Role;
        moved.TemporaryMind = ent.Comp.TemporaryMind;
        moved.PreviousMind = ent.Comp.PreviousMind;
        moved.User = ent.Comp.User;
        RemCompDeferred<PirateBitrunningThreatActorComponent>(ent.Owner);
    }

    private void OnGhostAttempt(GhostAttemptHandleEvent args)
    {
        if (args.Handled || args.Mind.OwnedEntity is not { } uid || !_actors.Contains(uid) ||
            !TryComp<PirateBitrunningThreatActorComponent>(uid, out var actor) ||
            !TryComp<MindComponent>(actor.TemporaryMind, out var current) || current != args.Mind)
            return;

        args.Handled = true;
        args.Result = true;
        ReturnPlayer(uid);
    }

    private void OnTerminating(Entity<PirateBitrunningThreatActorComponent> ent, ref EntityTerminatingEvent args)
        => ReturnPlayer(ent.Owner);

    private void OnStateChanged(Entity<PirateBitrunningThreatActorComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Dead)
            ReturnPlayer(ent.Owner);
    }

    private void OnBrainRemoved(Entity<PirateBitrunningThreatActorComponent> ent, ref BeforeBrainRemovedEvent args)
        => args.Blocked = true;

    private void OnBrainAdded(Entity<PirateBitrunningThreatActorComponent> ent, ref BeforeBrainAddedEvent args)
        => args.Blocked = true;

    private bool IsObjective(EntityUid uid)
        => HasComp<PirateBitrunningCrateComponent>(uid) || HasComp<PirateBitrunningCuriosityComponent>(uid) ||
           HasComp<PirateBitrunningObjectiveKeyComponent>(uid);

    private void OnPickupAttempt(Entity<PirateBitrunningThreatActorComponent> ent, ref PickupAttemptEvent args)
    {
        if (ent.Comp.BlocksObjectives && IsObjective(args.Item))
            args.Cancel();
    }

    private void OnPull(Entity<PirateBitrunningThreatActorComponent> ent, ref PullAttemptEvent args)
    {
        if (ent.Comp.BlocksObjectives && args.PullerUid == ent.Owner && IsObjective(args.PulledUid))
            args.Cancelled = true;
    }

    private void OnCollide(Entity<PirateBitrunningThreatActorComponent> ent, ref PreventCollideEvent args)
    {
        if (ent.Comp.BlocksObjectives && IsObjective(args.OtherEntity))
            args.Cancelled = true;
    }
}
