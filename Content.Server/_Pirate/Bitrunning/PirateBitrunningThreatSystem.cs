// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Ghost.Roles;
using Content.Server.Ghost.Roles.Components;
using Content.Server.NPC.Systems;
using Content.Server.Popups;
using Content.Server.Power.EntitySystems;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Emag.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Bitrunning;

public sealed partial class PirateBitrunningThreatSystem : EntitySystem
{
    [Dependency] private readonly NPCSystem _npcs = default!;
    [Dependency] private readonly PirateBitrunningRadioSystem _radio = default!;
    [Dependency] private readonly GhostRoleSystem _roles = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly EmagSystem _emag = default!;

    private bool _awake;
    private readonly List<EntityUid> _sleeping = new();
    private readonly HashSet<EntityUid> _offers = new();
    private readonly HashSet<EntityUid> _actors = new();
    private readonly List<EntityUid> _expired = new();
    private EntityUid? _grid;
    private EntityUid _console;
    private EntityUid? _server;
    private string _domain = string.Empty;
    private int _anchorsLeft;
    private PirateBitrunningThreatMeterComponent? _meter;
    private TimeSpan _nextUpdate;

    public int SpawnedThreats { get; private set; }

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
        SubscribeLocalEvent<PirateBitrunningSupportComponent, UseInHandEvent>(OnUse);
        SubscribeLocalEvent<PirateBitrunningThreatOfferComponent, TakeGhostRoleEvent>(OnTakeRole);
        InitializeActors();
        InitializeBreach();
    }

    private void OnRoundRestart(RoundRestartCleanupEvent args)
    {
        EndDomain();
    }

    public void AddThreat(int score)
    {
        if (_meter != null)
            _meter.Score += Math.Max(0, score);
    }

    public void BeginDomain(EntityUid console, EntityUid grid, string domainId, int scannerTier, EntityUid? server = null)
    {
        _console = console;
        _grid = grid;
        _server = server;
        _meter = EnsureComp<PirateBitrunningThreatMeterComponent>(server ?? console);
        _domain = domainId;
        _anchorsLeft = scannerTier;

        var roles = EntityQueryEnumerator<PirateBitrunningThreatOfferComponent, TransformComponent>();
        while (roles.MoveNext(out var uid, out var offer, out var xform))
        {
            if (xform.GridUid == grid && offer.Role == PirateBitrunningThreatRole.DomainActor)
            {
                offer.Target = uid;
                _offers.Add(uid);
            }
        }

        var threat = _meter.Score;
        var hacked = Jailbroken();
        var chance = Math.Clamp(threat * (hacked ? 0.4f : 0.2f), 5f, hacked ? 30f : 15f);
        var offerGlitch = _random.Prob(chance / 100f);

        if (SleepNpcs(grid, offerGlitch) is not { } target)
            return;

        var (role, cost) = _random.Next(threat >= 90 ? 3 : threat >= 50 ? 2 : 1) switch
        {
            2 => (PirateBitrunningThreatRole.Netguardian, 90),
            1 => (PirateBitrunningThreatRole.CyberTac, 50),
            _ => (PirateBitrunningThreatRole.CyberPolice, 0),
        };
        _meter.Score -= cost / 2;
        var offerId = role switch
        {
            PirateBitrunningThreatRole.CyberTac => "PirateBitrunningTacticalOffer",
            PirateBitrunningThreatRole.Netguardian => "PirateBitrunningGuardianOffer",
            _ => "PirateBitrunningGlitchOffer",
        };
        Offer(offerId, target, target, role, 20);
    }

    private bool IsCandidate(EntityUid uid)
        => Prototype(uid)?.ID is ("MobXenomorphDroneDungeon" or "MobXenomorphSentinelDungeon" or "MobBearGoon"
            or "PirateBitrunningRevolutionary" or "MobHivebotRanged" or "MobXenomorphHunterDungeon"
            or "MobSyndicateFootsoldier" or "MobClownGoblin" or "MobHivebot" or "MobHivebotStrong" or "MobBearSpace"
            or "PirateBitrunningAbductorAgent" or "PirateBitrunningPirate" or "PirateBitrunningBuccaneer"
            or "PirateBitrunningSyndicate" or "PirateBitrunningZombie" or "PirateBitrunningMimic" or "PirateBitrunningSoldier")
            && !HasComp<GhostRoleComponent>(uid) && Unoccupied(uid);

    private bool Unoccupied(EntityUid uid)
        => !HasComp<ActorComponent>(uid) && !HasComp<VisitingMindComponent>(uid) &&
           (!TryComp<MindContainerComponent>(uid, out var slot) || !slot.HasMind);

    private bool Available(EntityUid uid)
        => !TerminatingOrDeleted(uid) && !EntityManager.IsQueuedForDeletion(uid);

    private bool InDomain(EntityUid uid) => _grid != null && Available(uid) && Transform(uid).GridUid == _grid;

    private bool Active()
    {
        if (_grid is not { } grid || !Available(grid) || !Available(_console) ||
            !TryComp<PirateQuantumConsoleComponent>(_console, out var console) ||
            !console.Connected || console.Server != _server || console.ActiveDomain != _domain || !this.IsPowered(_console, EntityManager))
            return false;

        var request = new PirateBitrunningSupportEvent(CheckOnly: true, DomainOnly: true);
        RaiseLocalEvent(_console, ref request);
        return request.Allowed;
    }

    internal void SleepIfEmpty()
    {
        if (_awake && _actors.Count == 0 && _grid is { } grid)
            SleepNpcs(grid, false);
    }

    private EntityUid? SleepNpcs(EntityUid grid, bool offerGlitch)
    {
        _awake = false;
        // Sample only ordinary enemies in the new domain. Never replace bosses, objectives or ghost spawns.
        EntityUid? chosen = null;
        var count = 0;
        var children = Transform(grid).ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            // Keep the map and ghost offers live, but spare the HTN budget until somebody enters.
            if (HasComp<ActiveNPCComponent>(child) && Available(child) && Unoccupied(child))
                _sleeping.Add(child);

            if (offerGlitch && IsCandidate(child) && _random.Next(++count) == 0)
                chosen = child;
        }

        // Ending an active plan can change the contents of the grid.
        foreach (var uid in _sleeping)
            _npcs.SleepNPC(uid);

        return chosen;
    }

    internal void WakeDomain()
    {
        _awake = true;
        foreach (var uid in _sleeping)
        {
            if (InDomain(uid) && Unoccupied(uid) && !_mobState.IsIncapacitated(uid))
                _npcs.WakeNPC(uid);
        }

        _sleeping.Clear();
    }

    public void EndDomain()
    {
        _awake = false;
        _sleeping.Clear();
        _grid = null;
        _server = null;
        _meter = null;
        _nextWarning = default;
        foreach (var uid in _offers)
            RetireOffer(uid);

        _offers.Clear();
        _expired.AddRange(_actors);
        foreach (var uid in _expired)
            ReturnPlayer(uid);

        _expired.Clear();

        SpawnedThreats = 0;
        _nextUpdate = default;
    }

    public override void Update(float frameTime)
    {
        if (_grid == null || _offers.Count + _actors.Count == 0 || _timing.CurTime < _nextUpdate)
            return;

        _nextUpdate = _timing.CurTime + TimeSpan.FromMilliseconds(250);
        foreach (var uid in _offers)
        {
            if (!TryComp<PirateBitrunningThreatOfferComponent>(uid, out var offer) || !ValidOffer(uid, offer))
                _expired.Add(uid);
        }

        foreach (var uid in _expired)
        {
            _offers.Remove(uid);
            RetireOffer(uid);
        }

        _expired.Clear();
        foreach (var uid in _actors)
        {
            if (!InDomain(uid) || !TryComp<PirateBitrunningThreatActorComponent>(uid, out var actor) ||
                !Controlled(uid, actor))
                _expired.Add(uid);
            else if (actor.Glitch)
                UpdateBreach(uid, actor);
        }

        foreach (var uid in _expired)
            ReturnPlayer(uid);

        _expired.Clear();
    }

    private void OnUse(Entity<PirateBitrunningSupportComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled || !_hands.IsHolding(args.User, ent.Owner))
            return;

        args.Handled = true;
        var user = args.User;
        if (!Active() || !CanUse(user, ent.Owner) || ent.Comp.Offer != null)
        {
            Notify(user, "pirate-bitrunner-support-unavailable");
            return;
        }

        if (ent.Comp.Anchor)
        {
            if (_anchorsLeft < 1)
            {
                Notify(user, "pirate-bitrunner-support-limit");
                return;
            }

            var marker = SpawnAttachedTo("PirateBitrunningSpawnMarker", Transform(user).Coordinates);
            var request = new PirateBitrunningSupportEvent(marker);
            RaiseLocalEvent(_console, ref request);
            if (!request.Allowed)
            {
                QueueDel(marker);
                Notify(user, "pirate-bitrunner-support-unavailable");
                return;
            }

            _anchorsLeft--;
            Consume(ent.Owner, user, "pirate-bitrunner-anchor-created");
            return;
        }

        if (!RequestRetry(checkOnly: true))
        {
            Notify(user, "pirate-bitrunner-support-limit");
            return;
        }

        ent.Comp.Offer = Offer("PirateBitrunningHelperOffer", ent.Owner, user, PirateBitrunningThreatRole.Helper, 15);
        Notify(user, "pirate-bitrunner-support-search");
    }

    private bool CanUse(EntityUid user, EntityUid beacon)
        => InDomain(user) && Transform(user).ParentUid == _grid && _mobState.IsAlive(user) &&
           TryComp<PirateBitrunningAvatarComponent>(user, out var avatar) &&
           TryComp<PirateBitrunningSessionComponent>(avatar.OwnerBody, out var session) &&
           !session.Ending && session.Avatar == user && session.Console == _console &&
           InDomain(beacon) && _hands.IsHolding(user, beacon);

    private bool RequestRetry(bool checkOnly)
    {
        var request = new PirateBitrunningSupportEvent(CheckOnly: checkOnly);
        RaiseLocalEvent(_console, ref request);
        return request.Allowed;
    }

    private void Consume(EntityUid item, EntityUid user, string message)
    {
        AddThreat(1);
        QueueDel(item);
        Notify(user, message);
        if (_server is { } server && Available(server))
            _radio.AnnounceSupport(server, Loc.GetString(message));
        RaiseLocalEvent(new PirateQuantumConsoleUpdateEvent());
    }

    private void Notify(EntityUid user, string key)
    {
        if (Available(user))
            _popup.PopupEntity(Loc.GetString(key), user, user);
    }

    private EntityUid Offer(string prototype, EntityUid target, EntityUid caller, PirateBitrunningThreatRole role, int seconds)
    {
        var uid = SpawnAttachedTo(prototype, Transform(caller).Coordinates);
        var offer = Comp<PirateBitrunningThreatOfferComponent>(uid);
        offer.Target = target;
        offer.Caller = caller;
        offer.Role = role;
        offer.Expires = _timing.CurTime + TimeSpan.FromSeconds(seconds);
        _offers.Add(uid);
        return uid;
    }

    private bool ValidOffer(EntityUid uid, PirateBitrunningThreatOfferComponent offer)
    {
        if (!InDomain(uid) || !InDomain(offer.Target))
            return false;

        if (offer.Role == PirateBitrunningThreatRole.DomainActor)
            return Unoccupied(uid) && !_mobState.IsDead(uid);

        if (offer.Expires <= _timing.CurTime)
            return false;

        if (offer.Role == PirateBitrunningThreatRole.Helper)
            return TryComp<PirateBitrunningSupportComponent>(offer.Target, out var beacon) &&
                   beacon.Offer == uid && CanUse(offer.Caller, offer.Target);

        return Transform(offer.Target).ParentUid == _grid && IsCandidate(offer.Target);
    }

    private void RetireOffer(EntityUid uid)
    {
        if (TryComp<GhostRoleComponent>(uid, out var role))
            _roles.UnregisterGhostRole((uid, role));

        if (!TryComp<PirateBitrunningThreatOfferComponent>(uid, out var offer) ||
            offer.Role == PirateBitrunningThreatRole.DomainActor)
            return;

        if (offer.Role == PirateBitrunningThreatRole.Helper &&
            TryComp<PirateBitrunningSupportComponent>(offer.Target, out var beacon) && beacon.Offer == uid)
        {
            beacon.Offer = null;
            if (Available(offer.Target))
                Notify(offer.Caller, "pirate-bitrunner-support-expired");
        }

        QueueDel(uid);
    }
}
