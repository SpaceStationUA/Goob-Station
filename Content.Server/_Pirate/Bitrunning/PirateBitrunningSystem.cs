using System.Numerics;
using Content.Goobstation.Shared.MisandryBox.Mind;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Mind;
using Content.Server.Polymorph.Components;
using Content.Server.Polymorph.Systems;
using Content.Server.Popups;
using Content.Server.Power.EntitySystems;
using Content.Server.Station.Systems;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Atmos.Components;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Chat;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Eye.Blinding.Components;
using Content.Shared.FixedPoint;
using Content.Shared.Flash;
using Content.Shared.Interaction;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Polymorph;
using Content.Shared.Popups;
using Content.Shared.Power;
using Content.Shared.StatusEffect;
using Content.Shared.Stunnable;
using Content.Shared.Tools;
using Content.Shared.Tools.Systems;
using Robust.Server.Player;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._Pirate.Bitrunning;

public sealed class PirateBitrunningSystem : EntitySystem
{
    [Dependency] private readonly MapLoaderSystem _mapLoader = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly MindSystem _mind = default!;
    [Dependency] private readonly StationSpawningSystem _stationSpawning = default!;
    [Dependency] private readonly PolymorphSystem _polymorph = default!;
    [Dependency] private readonly IPlayerManager _playerManager = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly StatusEffectsSystem _status = default!;
    [Dependency] private readonly SharedStunSystem _stun = default!;
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly SharedBloodstreamSystem _bloodstream = default!;
    [Dependency] private readonly FlammableSystem _flammable = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedBuckleSystem _buckle = default!;
    [Dependency] private readonly SharedToolSystem _tool = default!;
    [Dependency] private readonly SharedChatSystem _chat = default!;
    [Dependency] private readonly SharedFlashSystem _flash = default!;
    [Dependency] private readonly SharedBodySystem _body = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;

    private static readonly ProtoId<ToolQualityPrototype> PryingQuality = "Prying";
    private static readonly ProtoId<DamageGroupPrototype>[] HealGroups = { "Brute", "Burn", "Toxin" };

    private static readonly SoundPathSpecifier TramCloseSound = new("/Audio/_Pirate/Machines/Bitrunning/tramclose.ogg");
    private static readonly SoundPathSpecifier TramOpenSound = new("/Audio/_Pirate/Machines/Bitrunning/tramopen.ogg");
    private static readonly SoundPathSpecifier SubmergeSound = new("/Audio/_Pirate/Machines/Bitrunning/submerge.ogg");
    private static readonly SoundPathSpecifier BlinkSound = new("/Audio/Magic/blink.ogg");
    private static readonly SoundPathSpecifier SplashSound = new("/Audio/Effects/Fluids/splash.ogg");
    private static readonly SoundPathSpecifier AlertSound = new("/Audio/_Pirate/Supermatter/status/terminal_alert.ogg");
    private static readonly SoundPathSpecifier PryingSound = new("/Audio/_Pirate/Machines/airlock_alien_prying.ogg");

    private static readonly AudioParams TramParams = AudioParams.Default.WithVolume(-4f);
    private static readonly AudioParams SubmergeParams = AudioParams.Default.WithVolume(-13f);
    private static readonly AudioParams BlinkParams = AudioParams.Default.WithVolume(-12f);
    private static readonly AudioParams SplashParams = AudioParams.Default.WithVolume(-4f);
    private static readonly AudioParams AlertParams = AudioParams.Default.WithVolume(-6f);

    private EntityUid? _loadedMap;
    private EntityUid? _loadedGrid;
    private string? _loadedDomainId;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateNetpodComponent, MapInitEvent>(OnNetpodMapInit);
        SubscribeLocalEvent<PirateNetpodComponent, ComponentShutdown>(OnNetpodShutdown);
        SubscribeLocalEvent<PirateNetpodComponent, StrappedEvent>(OnNetpodStrapped);
        SubscribeLocalEvent<PirateNetpodComponent, UnstrappedEvent>(OnNetpodUnstrapped);
        SubscribeLocalEvent<PirateNetpodComponent, UnstrapAttemptEvent>(OnNetpodUnstrapAttempt);
        SubscribeLocalEvent<PirateNetpodComponent, PirateNetpodEnterDoAfterEvent>(OnEnterDoAfter);
        SubscribeLocalEvent<PirateNetpodComponent, PirateNetpodPriedDoAfterEvent>(OnPriedDoAfter);
        SubscribeLocalEvent<PirateNetpodComponent, InteractUsingEvent>(OnNetpodInteractUsing);
        SubscribeLocalEvent<PirateNetpodComponent, PowerChangedEvent>(OnNetpodPowerChanged);
        SubscribeLocalEvent<PirateBitrunningExitMarkerComponent, PirateBitrunnerExitDoAfterEvent>(OnExitDoAfter);
        SubscribeLocalEvent<TemporaryMindComponent, PolymorphedEvent>(OnTemporaryMindPolymorphed);
    }

    private void OnNetpodMapInit(Entity<PirateNetpodComponent> ent, ref MapInitEvent args)
    {
        EnsureNetpodOverlay(ent);
        RefreshNetpodVisual(ent);
    }

    private void OnNetpodShutdown(Entity<PirateNetpodComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.Overlay is { } overlay && Exists(overlay))
            Del(overlay);

        ent.Comp.Overlay = null;
    }

    private void EnsureNetpodOverlay(Entity<PirateNetpodComponent> ent)
    {
        if (ent.Comp.Overlay is { } existing && Exists(existing))
            return;

        var overlay = Spawn("PirateNetpodOverlay", Transform(ent.Owner).Coordinates);
        var overlayXform = Transform(overlay);
        _transform.SetParent(overlay, overlayXform, ent.Owner);
        _transform.SetCoordinates(overlay, overlayXform, new EntityCoordinates(ent.Owner, Vector2.Zero));
        overlayXform.LocalRotation = Angle.Zero;
        ent.Comp.Overlay = overlay;
    }

    private void OnNetpodStrapped(Entity<PirateNetpodComponent> ent, ref StrappedEvent args)
    {
        var user = args.Buckle.Owner;
        if (HasComp<PirateBitrunningSessionComponent>(user))
            return;

        if (ent.Comp.Occupant != null)
            return;

        if (!_playerManager.TryGetSessionByEntity(user, out _))
            return;

        if (_mobState.IsDead(user))
        {
            _popup.PopupEntity(Loc.GetString("pirate-bitrunner-netpod-invalid-occupant"), user, user, PopupType.SmallCaution);
            return;
        }

        if (GetActiveDomain().domainId == null)
        {
            _popup.PopupEntity(Loc.GetString("pirate-bitrunner-netpod-nothing-loaded"), user, user, PopupType.SmallCaution);
            return;
        }

        ent.Comp.Occupant = user;
        ent.Comp.IsOpen = false;
        ent.Comp.ClosingEnd = _timing.CurTime + ent.Comp.ClosingTime;
        SetNetpodState(ent, PirateNetpodState.Closing);
        _audio.PlayPvs(TramCloseSound, ent.Owner, TramParams);
        _popup.PopupEntity(Loc.GetString("pirate-bitrunner-netpod-establishing"), user, user, PopupType.Small);

        var doAfter = new DoAfterArgs(EntityManager, user, ent.Comp.EnterDelay, new PirateNetpodEnterDoAfterEvent(), ent.Owner, target: ent.Owner)
        {
            BreakOnMove = true,
            BreakOnDamage = false,
            NeedHand = false,
            RequireCanInteract = false,
            DistanceThreshold = null,
            MovementThreshold = 0.5f,
            BlockDuplicate = true,
            CancelDuplicate = true,
        };

        if (_doAfter.TryStartDoAfter(doAfter, out var id))
            ent.Comp.EnterDoAfterId = id;
        else
            OpenPod(ent);
    }

    private void OnNetpodUnstrapped(Entity<PirateNetpodComponent> ent, ref UnstrappedEvent args)
    {
        var user = args.Buckle.Owner;

        if (ent.Comp.EnterDoAfterId is { } id)
        {
            _doAfter.Cancel(id);
            ent.Comp.EnterDoAfterId = null;
        }

        if (ent.Comp.Occupant != user)
            return;

        if (ent.Comp.Connected && HasComp<PirateBitrunningSessionComponent>(user))
        {
            ForceDisconnect(ent, user);
            return;
        }

        OpenPod(ent, ejectOccupant: false);
    }

    private void OnNetpodUnstrapAttempt(Entity<PirateNetpodComponent> ent, ref UnstrapAttemptEvent args)
    {
        var user = args.Buckle.Owner;
        if (ent.Comp.Occupant != user)
            return;

        if (!ent.Comp.Connected || !HasComp<PirateBitrunningSessionComponent>(user))
            return;

        args.Cancelled = true;
        ForceDisconnect(ent, user);
    }

    private void OnEnterDoAfter(Entity<PirateNetpodComponent> ent, ref PirateNetpodEnterDoAfterEvent args)
    {
        ent.Comp.EnterDoAfterId = null;

        if (args.Cancelled || args.Handled)
            return;

        var user = args.User;
        if (ent.Comp.Occupant != user || HasComp<PirateBitrunningSessionComponent>(user) || _mobState.IsDead(user))
            return;

        if (!TryComp<BuckleComponent>(user, out var buckle) || buckle.BuckledTo != ent.Owner)
            return;

        if (!_playerManager.TryGetSessionByEntity(user, out var session))
            return;

        var (console, domainId) = GetActiveDomain();
        if (console == null || domainId == null)
        {
            _popup.PopupEntity(Loc.GetString("pirate-bitrunner-netpod-nothing-loaded"), user, user, PopupType.SmallCaution);
            OpenPod(ent);
            return;
        }

        if (!EnsureMap(domainId))
        {
            _popup.PopupEntity(Loc.GetString("pirate-bitrunner-netpod-failed"), user, user, PopupType.SmallCaution);
            OpenPod(ent);
            return;
        }

        EnterDomain(ent, user, session, console.Value, domainId);
    }

    private void EnterDomain(Entity<PirateNetpodComponent> netpod, EntityUid user, ICommonSession session, EntityUid console, string domainId)
    {
        var spawnCoords = GetSpawnCoordinates();
        var avatar = _stationSpawning.SpawnPlayerMob(spawnCoords, null, null, null);
        _stationSpawning.EquipStartingGear(avatar, "ThunderdomeBaseGear");

        var bitSession = EnsureComp<PirateBitrunningSessionComponent>(user);
        bitSession.ReturnCoordinates = Transform(user).Coordinates;
        bitSession.DomainId = domainId;
        bitSession.Console = console;
        bitSession.Avatar = avatar;
        bitSession.Netpod = netpod.Owner;
        bitSession.ExitDoAfterId = null;
        bitSession.NextExitAttempt = TimeSpan.Zero;

        if (!TrySwapTempMind(session, user, avatar))
        {
            QueueDel(avatar);
            RemComp<PirateBitrunningSessionComponent>(user);
            _popup.PopupEntity(Loc.GetString("pirate-bitrunner-netpod-failed"), user, user, PopupType.SmallCaution);
            OpenPod(netpod);
            return;
        }

        if (TryComp<FlammableComponent>(user, out var flammable))
            _flammable.Extinguish(user, flammable);

        ApplyStaticVision(user, netpod.Comp.EnterStaticVisionTime);
        PlayLocalSound(user, SubmergeSound, SubmergeParams);

        ApplyStaticVision(avatar, netpod.Comp.EnterStaticVisionTime);
        ApplyTemporaryBlindness(avatar, netpod.Comp.EnterBlindTime);
        ApplyScreenEffect(avatar, netpod.Comp.EnterScreenEffectTime, returning: false);
        PlayLocalSound(avatar, BlinkSound, BlinkParams);

        netpod.Comp.Occupant = user;
        netpod.Comp.Connected = true;
        netpod.Comp.NextHeal = _timing.CurTime + TimeSpan.FromSeconds(1);
        RefreshNetpodVisual(netpod);
    }

    private void OnNetpodInteractUsing(Entity<PirateNetpodComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !_tool.HasQuality(args.Used, PryingQuality))
            return;

        if (ent.Comp.Occupant is not { } occupant || Deleted(occupant))
            return;

        args.Handled = true;

        if (ent.Comp.Connected && HasComp<PirateBitrunningSessionComponent>(occupant))
        {
            PlayLocalSound(occupant, AlertSound, AlertParams);
            _popup.PopupEntity(Loc.GetString("pirate-bitrunner-netpod-pry-alert"), ent.Owner, occupant, PopupType.MediumCaution);
        }

        _audio.PlayPvs(PryingSound, ent.Owner);
        _tool.UseTool(args.Used, args.User, ent.Owner, ent.Comp.PryTime, PryingQuality, new PirateNetpodPriedDoAfterEvent());
    }

    private void OnPriedDoAfter(Entity<PirateNetpodComponent> ent, ref PirateNetpodPriedDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;

        args.Handled = true;

        if (ent.Comp.Occupant is not { } occupant || Deleted(occupant))
            return;

        if (ent.Comp.Connected && HasComp<PirateBitrunningSessionComponent>(occupant))
            ForceDisconnect(ent, occupant);
        else
            OpenPod(ent);
    }

    private void OnNetpodPowerChanged(Entity<PirateNetpodComponent> ent, ref PowerChangedEvent args)
    {
        if (args.Powered)
        {
            RefreshNetpodVisual(ent);
            return;
        }

        if (ent.Comp.IsOpen)
            return;

        if (ent.Comp.Occupant is { } occupant && !Deleted(occupant))
        {
            if (ent.Comp.Connected && HasComp<PirateBitrunningSessionComponent>(occupant))
                ForceDisconnect(ent, occupant);
            else
                OpenPod(ent);
            return;
        }

        OpenPod(ent, ejectOccupant: false);
    }

    private void OnExitDoAfter(Entity<PirateBitrunningExitMarkerComponent> ent, ref PirateBitrunnerExitDoAfterEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;

        var avatar = args.User;
        var query = EntityQueryEnumerator<PirateBitrunningSessionComponent>();
        while (query.MoveNext(out var owner, out var session))
        {
            if (session.Avatar != avatar)
                continue;

            session.ExitDoAfterId = null;

            if (args.Cancelled)
                return;

            if ((Transform(avatar).WorldPosition - Transform(ent.Owner).WorldPosition).Length() > GetExitRadius(session))
                return;

            EndSession(owner, session, causeDamage: false);
            return;
        }
    }

    private void SetNetpodState(Entity<PirateNetpodComponent> netpod, PirateNetpodState state)
    {
        netpod.Comp.State = state;
        _appearance.SetData(netpod.Owner, PirateNetpodVisuals.State, state);

        if (netpod.Comp.Overlay is { } overlay && !TerminatingOrDeleted(overlay))
            _appearance.SetData(overlay, PirateNetpodVisuals.State, state);
    }

    private void RefreshNetpodVisual(Entity<PirateNetpodComponent> netpod, bool force = false)
    {
        if (!force && netpod.Comp.State is PirateNetpodState.Closing or PirateNetpodState.Opening)
            return;

        if (!this.IsPowered(netpod.Owner, EntityManager))
        {
            SetNetpodState(netpod, PirateNetpodState.Off);
            return;
        }

        if (netpod.Comp.IsOpen)
        {
            SetNetpodState(netpod, PirateNetpodState.Open);
            return;
        }

        SetNetpodState(netpod, netpod.Comp.Connected ? PirateNetpodState.ClosedActive : PirateNetpodState.Closed);
    }

    private void OpenPod(Entity<PirateNetpodComponent> netpod, bool ejectOccupant = true)
    {
        var occupant = netpod.Comp.Occupant;

        if (netpod.Comp.EnterDoAfterId is { } id)
        {
            _doAfter.Cancel(id);
            netpod.Comp.EnterDoAfterId = null;
        }

        netpod.Comp.ClosingEnd = null;
        netpod.Comp.AutoDisconnectEnd = null;
        netpod.Comp.Occupant = null;
        netpod.Comp.Connected = false;
        netpod.Comp.IsOpen = true;
        netpod.Comp.OpeningEnd = _timing.CurTime + netpod.Comp.OpeningTime;
        SetNetpodState(netpod, PirateNetpodState.Opening);
        _audio.PlayPvs(TramOpenSound, netpod.Owner, TramParams);

        if (!ejectOccupant || occupant is not { } user || Deleted(user))
            return;

        if (TryComp<BuckleComponent>(user, out var buckle) && buckle.BuckledTo == netpod.Owner)
            _buckle.TryUnbuckle((user, buckle), user, popup: true);
    }

    private void ForceDisconnect(Entity<PirateNetpodComponent> netpod, EntityUid occupant)
    {
        if (netpod.Comp.Connected && TryComp<PirateBitrunningSessionComponent>(occupant, out var session) && session.Netpod == netpod.Owner)
        {
            EndSession(occupant, session, causeDamage: true);
            return;
        }

        OpenPod(netpod);
    }

    private void OnTemporaryMindPolymorphed(Entity<TemporaryMindComponent> ent, ref PolymorphedEvent args)
    {
        if (ent.Owner != args.OldEntity)
            return;

        var query = EntityQueryEnumerator<PirateBitrunningSessionComponent>();
        while (query.MoveNext(out _, out var session))
        {
            if (session.Avatar != args.OldEntity)
                continue;

            session.Avatar = args.NewEntity;

            var originalMind = ent.Comp.OriginalMind;
            var disposableMind = ent.Comp.DisposableMind;
            RemComp<TemporaryMindComponent>(ent.Owner);

            if (!Deleted(args.NewEntity))
            {
                var temp = EnsureComp<TemporaryMindComponent>(args.NewEntity);
                temp.OriginalMind = originalMind;
                temp.DisposableMind = disposableMind;
            }

            return;
        }
    }

    private void EndSession(EntityUid owner, PirateBitrunningSessionComponent session, bool causeDamage)
    {
        var netpodUid = session.Netpod;

        if (session.Avatar is { } avatar && !Deleted(avatar))
        {
            // Pirate: end a temporary avatar polymorph before restoring the pilot.
            if (HasComp<PolymorphedEntityComponent>(avatar))
                _polymorph.Revert(avatar);

            if (session.Avatar is { } currentAvatar && !Deleted(currentAvatar))
            {
                RemComp<PirateGondolaMutationComponent>(currentAvatar);
                TryRestoreToOriginalBody(currentAvatar);
                QueueDel(currentAvatar);
            }
        }

        RemComp<PirateBitrunningSessionComponent>(owner);

        if (netpodUid is { } uid && !Deleted(uid) && TryComp<PirateNetpodComponent>(uid, out var netpod))
            DisconnectOccupant(new Entity<PirateNetpodComponent>(uid, netpod), owner, causeDamage);
    }

    private void DisconnectOccupant(Entity<PirateNetpodComponent> netpod, EntityUid occupant, bool causeDamage)
    {
        netpod.Comp.Connected = false;

        if (Deleted(occupant) || _mobState.IsDead(occupant))
        {
            OpenPod(netpod);
            return;
        }

        PlayLocalSound(occupant, BlinkSound, BlinkParams);
        ApplyStaticVision(occupant, netpod.Comp.DisconnectStaticVisionTime);
        ApplyTemporaryBlindness(occupant, netpod.Comp.DisconnectBlindTime);
        ApplyScreenEffect(occupant, netpod.Comp.DisconnectScreenEffectTime, returning: true);
        _stun.TryUpdateParalyzeDuration(occupant, netpod.Comp.DisconnectStunTime);

        if (!this.IsPowered(netpod.Owner, EntityManager))
        {
            OpenPod(netpod);
            return;
        }

        var healTime = netpod.Comp.DisconnectFullHealthTime;
        if (TryComp<DamageableComponent>(occupant, out var damageable) && damageable.TotalDamage > FixedPoint2.Zero)
            healTime = netpod.Comp.DisconnectHealTime;

        netpod.Comp.AutoDisconnectEnd = _timing.CurTime + healTime;
        RefreshNetpodVisual(netpod);

        if (!causeDamage)
            return;

        _flash.Flash(occupant, null, null, TimeSpan.FromSeconds(1), 1f, displayPopup: false);

        if (TryComp<BodyComponent>(occupant, out var body)
            && _body.TryGetBodyOrganEntityComps<BrainComponent>((occupant, body), out var brains)
            && brains.Count > 0
            && HasComp<DamageableComponent>(brains[0].Owner))
        {
            var brainDamage = new DamageSpecifier
            {
                DamageDict = new Dictionary<string, FixedPoint2>
                {
                    { "Blunt", 40 },
                },
            };
            _damageable.TryChangeDamage(brains[0].Owner, brainDamage, true, false);
        }

        _chat.TryEmoteWithChat(occupant, "Scream", ignoreActionBlocker: true);
        _popup.PopupEntity(Loc.GetString("pirate-bitrunner-netpod-force-disconnect"), occupant, occupant, PopupType.MediumCaution);
    }

    private void AutoDisconnect(Entity<PirateNetpodComponent> netpod)
    {
        if (netpod.Comp.Occupant is not { } occupant || Deleted(occupant))
        {
            OpenPod(netpod, ejectOccupant: false);
            return;
        }

        PlayLocalSound(occupant, SplashSound, SplashParams);
        _popup.PopupEntity(Loc.GetString("pirate-bitrunner-netpod-auto-disconnect"), occupant, occupant, PopupType.Small);
        OpenPod(netpod);
    }

    private void HealOccupant(EntityUid occupant, float perSecond, float bloodPerSecond)
    {
        if (!TryComp<DamageableComponent>(occupant, out _))
            return;

        var heal = new DamageSpecifier();
        foreach (var groupId in HealGroups)
        {
            var group = _proto.Index(groupId);
            var amount = -(perSecond / group.DamageTypes.Count);
            foreach (var type in group.DamageTypes)
                heal.DamageDict[type] = FixedPoint2.New(amount);
        }

        _damageable.TryChangeDamage(occupant, heal, ignoreResistances: true, interruptsDoAfters: false);
        _bloodstream.TryModifyBloodLevel(occupant, FixedPoint2.New(bloodPerSecond));
    }

    private void ApplyStaticVision(EntityUid uid, TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
            return;

        _status.TryAddStatusEffect<BlurryVisionComponent>(uid, "BlurryVision", duration, true);
    }

    private void ApplyTemporaryBlindness(EntityUid uid, TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
            return;

        _status.TryAddStatusEffect<TemporaryBlindnessComponent>(uid, "TemporaryBlindness", duration, true);
    }

    private void ApplyScreenEffect(EntityUid uid, TimeSpan duration, bool returning)
    {
        if (duration <= TimeSpan.Zero)
            return;

        var effect = EnsureComp<PirateCyberspaceTransitionComponent>(uid);
        effect.Duration = duration;
        effect.Returning = returning;
        effect.EndTime = _timing.CurTime + duration;
        Dirty(uid, effect);
    }

    private void PlayLocalSound(EntityUid uid, SoundSpecifier sound, AudioParams? audioParams = null)
    {
        if (!_playerManager.TryGetSessionByEntity(uid, out var session))
            return;

        _audio.PlayGlobal(sound, session, audioParams);
    }

    private float GetExitRadius(PirateBitrunningSessionComponent session)
    {
        if (session.Netpod is { } netpodUid && TryComp<PirateNetpodComponent>(netpodUid, out var netpod))
            return netpod.ExitRadius;

        return 1.5f;
    }

    private EntityCoordinates GetSpawnCoordinates()
    {
        var markerQuery = EntityQueryEnumerator<PirateBitrunningSpawnMarkerComponent, TransformComponent>();
        while (markerQuery.MoveNext(out _, out _, out var xform))
        {
            if (_loadedGrid is { } grid && xform.GridUid == grid)
                return xform.Coordinates;
        }

        return new EntityCoordinates(_loadedGrid!.Value, 20f, 20f);
    }

    private (EntityUid? console, string? domainId) GetActiveDomain()
    {
        var query = EntityQueryEnumerator<PirateQuantumConsoleComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.ActiveDomain != null)
                return (uid, comp.ActiveDomain);
        }

        return (null, null);
    }

    public bool EnsureMap(string domainId)
    {
        if (_loadedMap != null && !Deleted(_loadedMap.Value) &&
            _loadedGrid != null && !Deleted(_loadedGrid.Value) &&
            _loadedDomainId == domainId)
        {
            return true;
        }

        if (_loadedMap != null && !Deleted(_loadedMap.Value))
            QueueDel(_loadedMap.Value);

        _loadedMap = null;
        _loadedGrid = null;
        _loadedDomainId = null;

        if (!_mapLoader.TryLoadGrid(
                new ResPath($"/Maps/_Pirate/VirtualDomains/{domainId}.yml"),
                out var map,
                out var grid,
                options: new Robust.Shared.EntitySerialization.DeserializationOptions { InitializeMaps = true }))
        {
            if (map != default)
                QueueDel(map!.Value.Owner);
            return false;
        }

        _loadedMap = map!.Value.Owner;
        _loadedGrid = grid!.Value.Owner;
        _loadedDomainId = domainId;

        if (!EntityQueryEnumerator<PirateBitrunningExitMarkerComponent>().MoveNext(out _, out _))
            Spawn("PirateBitrunningExitMarker", new EntityCoordinates(_loadedGrid.Value, 20f, 18f));
        if (!EntityQueryEnumerator<PirateBitrunningDeliveryPointComponent>().MoveNext(out _, out _))
            Spawn("PirateBitrunningDeliveryPoint", new EntityCoordinates(_loadedGrid.Value, 20f, 21f));
        if (!EntityQueryEnumerator<PirateBitrunningSpawnMarkerComponent>().MoveNext(out _, out _))
            Spawn("PirateBitrunningSpawnMarker", new EntityCoordinates(_loadedGrid.Value, 20f, 20f));
        return true;
    }

    public void UnloadDomain()
    {
        if (EntityQueryEnumerator<PirateBitrunningSessionComponent>().MoveNext(out _, out _))
            return;

        UnloadMap();
    }

    private void UnloadMap()
    {
        if (_loadedMap != null && !Deleted(_loadedMap.Value))
            QueueDel(_loadedMap.Value);

        _loadedMap = null;
        _loadedGrid = null;
        _loadedDomainId = null;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _timing.CurTime;

        if (_loadedMap != null && GetActiveDomain().domainId == null &&
            !EntityQueryEnumerator<PirateBitrunningSessionComponent>().MoveNext(out _, out _))
            UnloadMap();

        var effectQuery = EntityQueryEnumerator<PirateCyberspaceTransitionComponent>();
        List<EntityUid>? expiredEffects = null;
        while (effectQuery.MoveNext(out var effectUid, out var effect))
        {
            if (curTime >= effect.EndTime)
                (expiredEffects ??= new List<EntityUid>()).Add(effectUid);
        }

        if (expiredEffects != null)
        {
            foreach (var effectUid in expiredEffects)
                RemComp<PirateCyberspaceTransitionComponent>(effectUid);
        }

        var netpodQuery = EntityQueryEnumerator<PirateNetpodComponent>();
        while (netpodQuery.MoveNext(out var uid, out var netpod))
        {
            var ent = new Entity<PirateNetpodComponent>(uid, netpod);

            if (netpod.ClosingEnd is { } closingEnd && curTime >= closingEnd)
            {
                netpod.ClosingEnd = null;
                if (netpod.State == PirateNetpodState.Closing)
                    RefreshNetpodVisual(ent, force: true);
            }

            if (netpod.OpeningEnd is { } openingEnd && curTime >= openingEnd)
            {
                netpod.OpeningEnd = null;
                if (netpod.State == PirateNetpodState.Opening)
                    RefreshNetpodVisual(ent, force: true);
            }

            if (netpod.AutoDisconnectEnd is { } autoEnd && curTime >= autoEnd)
            {
                netpod.AutoDisconnectEnd = null;
                AutoDisconnect(ent);
                continue;
            }

            if (!netpod.Connected || netpod.Occupant is not { } occupant || Deleted(occupant))
                continue;

            if (!HasComp<PirateBitrunningSessionComponent>(occupant) || curTime < netpod.NextHeal)
                continue;

            netpod.NextHeal = curTime + TimeSpan.FromSeconds(1);
            HealOccupant(occupant, netpod.HealingPerSecond, netpod.HealingBloodPerSecond);
        }

        var exitMarkers = new List<EntityUid>();
        var markerQuery = EntityQueryEnumerator<PirateBitrunningExitMarkerComponent>();
        while (markerQuery.MoveNext(out var uid, out _))
            exitMarkers.Add(uid);

        if (exitMarkers.Count > 0)
        {
            var sessionQuery = EntityQueryEnumerator<PirateBitrunningSessionComponent>();
            while (sessionQuery.MoveNext(out _, out var session))
            {
                if (session.Avatar is not { } avatar || Deleted(avatar))
                    continue;

                if (session.ExitDoAfterId != null || curTime < session.NextExitAttempt)
                    continue;

                var radius = GetExitRadius(session);

                foreach (var marker in exitMarkers)
                {
                    if ((Transform(avatar).WorldPosition - Transform(marker).WorldPosition).Length() > radius)
                        continue;

                    session.NextExitAttempt = curTime + TimeSpan.FromSeconds(0.5f);
                    _popup.PopupEntity(Loc.GetString("pirate-bitrunner-netpod-disconnecting"), avatar, avatar, PopupType.Small);

                    var delay = TimeSpan.FromSeconds(3);
                    if (session.Netpod is { } netpodUid && TryComp<PirateNetpodComponent>(netpodUid, out var netpodComp))
                        delay = netpodComp.ExitDelay;

                    var doAfter = new DoAfterArgs(EntityManager, avatar, delay, new PirateBitrunnerExitDoAfterEvent(), marker, target: marker)
                    {
                        BreakOnMove = true,
                        BreakOnDamage = false,
                        NeedHand = false,
                        RequireCanInteract = false,
                        DistanceThreshold = 1.5f,
                        MovementThreshold = 0.5f,
                        BlockDuplicate = true,
                        CancelDuplicate = true,
                    };

                    if (_doAfter.TryStartDoAfter(doAfter, out var id))
                        session.ExitDoAfterId = id;

                    break;
                }
            }
        }

        var deliveryPoints = new List<EntityUid>();
        var deliveryQuery = EntityQueryEnumerator<PirateBitrunningDeliveryPointComponent>();
        while (deliveryQuery.MoveNext(out var uid, out _))
            deliveryPoints.Add(uid);

        foreach (var point in deliveryPoints)
        {
            EntityUid? crate = null;
            var crateQuery = EntityQueryEnumerator<PirateBitrunningCrateComponent>();
            while (crateQuery.MoveNext(out var uid, out _))
            {
                var distance = (Transform(uid).WorldPosition - Transform(point).WorldPosition).Length();
                if (distance <= 1.5f)
                {
                    crate = uid;
                    break;
                }
            }

            if (crate is { } found)
                HandleDelivery(found);
        }
    }

    private void HandleDelivery(EntityUid crate)
    {
        if (!TryComp<PirateBitrunningCrateComponent>(crate, out var crateComp))
            return;

        EntityUid? console = null;
        var consoleQuery = EntityQueryEnumerator<PirateQuantumConsoleComponent>();
        while (consoleQuery.MoveNext(out var uid, out var comp))
        {
            if (comp.ActiveDomain == _loadedDomainId)
            {
                console = uid;
                break;
            }
        }

        if (console is { } consoleUid && TryComp<PirateQuantumConsoleComponent>(consoleUid, out var consoleComp))
        {
            consoleComp.Stars += 1 + (consoleComp.Randomized ? 1 : 0);
            consoleComp.ActiveDomain = null;
            consoleComp.Randomized = false;
            RaiseLocalEvent(new PirateQuantumConsoleUpdateEvent());
        }

        EntityUid? byteforge = null;
        var forgeQuery = EntityQueryEnumerator<PirateByteforgeComponent>();
        if (forgeQuery.MoveNext(out var forgeUid, out _))
            byteforge = forgeUid;

        var spawnCoordinates = byteforge != null
            ? Transform(byteforge.Value).Coordinates
            : console != null
                ? Transform(console.Value).Coordinates
                : (EntityCoordinates?)null;

        if (spawnCoordinates is { } coords)
            Spawn(crateComp.DecryptedCrate, coords);

        if (byteforge is { } forge)
            FlickerByteforge(forge);

        QueueDel(crate);
    }

    private void FlickerByteforge(EntityUid forge)
    {
        _appearance.SetData(forge, PirateByteforgeVisuals.Flicker, true);
        _audio.PlayPvs(BlinkSound, forge, BlinkParams);
        Timer.Spawn(TimeSpan.FromSeconds(1), () =>
        {
            if (!TerminatingOrDeleted(forge))
                _appearance.SetData(forge, PirateByteforgeVisuals.Flicker, false);
        });
    }

    private bool TrySwapTempMind(ICommonSession session, EntityUid originalBody, EntityUid newBody)
    {
        if (session.AttachedEntity is not { Valid: true } currentEntity)
            return false;

        if (!_mind.TryGetMind(currentEntity, out var origMindId, out var origMind))
            return false;

        var userId = origMind.UserId;
        _mind.UnVisit(origMindId, origMind);
        _mind.SetUserId(origMindId, null, origMind);

        var newMind = _mind.CreateMind(userId, origMind.CharacterName);
        _mind.TransferTo(newMind, newBody);
        _playerManager.SetAttachedEntity(session, newBody);

        var comp = EnsureComp<TemporaryMindComponent>(newBody);
        comp.OriginalMind = origMindId;
        comp.DisposableMind = newMind;

        return true;
    }

    private bool TryRestoreToOriginalBody(EntityUid temporaryBody)
    {
        if (!TryComp<TemporaryMindComponent>(temporaryBody, out var temp))
            return false;

        if (!TryComp<MindComponent>(temp.OriginalMind, out var origMind))
            return false;

        var originalBody = origMind.OwnedEntity;
        if (originalBody == null || !Exists(originalBody.Value))
            return false;

        if (Exists(temp.DisposableMind))
        {
            _mind.WipeMind(temp.DisposableMind);
            QueueDel(temp.DisposableMind);
        }

        if (TryComp<MindComponent>(temp.OriginalMind, out var origMind2)
            && origMind2.OriginalOwnerUserId is { } userId)
        {
            _mind.SetUserId(temp.OriginalMind, userId);
        }

        if (origMind.UserId is { } sessionUserId && _playerManager.TryGetSessionById(sessionUserId, out var session))
            _playerManager.SetAttachedEntity(session, originalBody.Value);

        RemComp<TemporaryMindComponent>(temporaryBody);
        return true;
    }
}
