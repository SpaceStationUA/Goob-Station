// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Goobstation.Common.Body;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Ghost;
using Content.Server.Mind;
using Content.Server.Polymorph.Components;
using Content.Server.Polymorph.Systems;
using Content.Server.Popups;
using Content.Server.Power.EntitySystems;
using Content.Server.Station.Systems;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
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
using Content.Shared.FixedPoint;
using Content.Shared.Flash;
using Content.Shared.GameTicking;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Inventory;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Polymorph;
using Content.Shared.Popups;
using Content.Shared.Power;
using Content.Shared.StatusEffectNew;
using Content.Shared.Stunnable;
using Content.Shared.Tools;
using Content.Shared.Tools.Systems;
using Content.Shared.Verbs;
using Robust.Server.Player;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._Pirate.Bitrunning;

[RegisterComponent]
public sealed partial class PirateBitrunningHostMeterComponent : Component;

public sealed partial class PirateBitrunningSystem : EntitySystem
{
    [Dependency] private readonly MapLoaderSystem _mapLoader = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly MindSystem _mind = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly PirateBitrunnerProfileSystem _profiles = default!;
    [Dependency] private readonly PirateBitrunningObjectiveSystem _objectives = default!;
    [Dependency] private readonly StationSpawningSystem _stationSpawning = default!;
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
    [Dependency] private readonly SharedMapSystem _mapSystem = default!;
    [Dependency] private readonly PirateBitrunnerDiskSystem _disks = default!;
    [Dependency] private readonly PolymorphSystem _polymorph = default!;
    [Dependency] private readonly MobThresholdSystem _threshold = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedIdCardSystem _idCards = default!;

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

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateQuantumConsoleComponent, PirateBitrunningSupportEvent>(OnSupport);
        SubscribeLocalEvent<PirateQuantumConsoleComponent, PirateQuantumShutdownDoAfterEvent>(OnShutdownDoAfter);
        SubscribeLocalEvent<PirateBitrunningAvatarComponent, GetVerbsEvent<Verb>>(OnSafeExitVerbs);
        SubscribeLocalEvent<PirateNetpodComponent, DamageChangedEvent>(OnPodDamage);
        SubscribeLocalEvent<PirateBitrunningHostMeterComponent, UseInHandEvent>(OnHostCheck);
        SubscribeLocalEvent<PirateNetpodComponent, MapInitEvent>(OnNetpodMapInit);
        SubscribeLocalEvent<PirateNetpodComponent, ComponentShutdown>(OnNetpodShutdown);
        SubscribeLocalEvent<PirateNetpodComponent, StrapAttemptEvent>(OnStrapAttempt);
        SubscribeLocalEvent<PirateNetpodComponent, StrappedEvent>(OnNetpodStrapped);
        SubscribeLocalEvent<PirateNetpodComponent, UnstrappedEvent>(OnNetpodUnstrapped);
        SubscribeLocalEvent<PirateNetpodComponent, UnstrapAttemptEvent>(OnNetpodUnstrapAttempt);
        SubscribeLocalEvent<PirateNetpodComponent, PirateNetpodEnterDoAfterEvent>(OnEnterDoAfter);
        SubscribeLocalEvent<PirateNetpodComponent, PirateNetpodPriedDoAfterEvent>(OnPriedDoAfter);
        SubscribeLocalEvent<PirateNetpodComponent, InteractUsingEvent>(OnNetpodInteractUsing);
        SubscribeLocalEvent<PirateNetpodComponent, PowerChangedEvent>(OnNetpodPowerChanged);
        SubscribeLocalEvent<PirateBitrunningExitMarkerComponent, PirateBitrunnerExitDoAfterEvent>(OnExitDoAfter);
        SubscribeLocalEvent<PirateBitrunningSessionComponent, EntityTerminatingEvent>(OnBodyDeleted,
            before: [typeof(MindSystem)], after: [typeof(PolymorphSystem)]);
        SubscribeLocalEvent<PirateBitrunningAvatarComponent, EntityTerminatingEvent>(OnAvatarDeleted,
            before: [typeof(MindSystem)], after: [typeof(PolymorphSystem)]);
        SubscribeLocalEvent<PirateBitrunningAvatarComponent, BeforeBrainRemovedEvent>(OnAvatarBrainRemoved);
        SubscribeLocalEvent<PirateBitrunningAvatarComponent, BeforeBrainAddedEvent>(OnAvatarBrainAdded);
        SubscribeLocalEvent<PirateBitrunningAvatarComponent, PolymorphedEvent>(OnAvatarPolymorphed);
        SubscribeLocalEvent<PirateBitrunningAvatarComponent, DamageChangedEvent>(OnAvatarDamage);
        SubscribeLocalEvent<GhostAttemptHandleEvent>(OnGhostAttempt);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    private void OnNetpodMapInit(Entity<PirateNetpodComponent> ent, ref MapInitEvent args)
    {
        EnsureNetpodOverlay(ent);
        RefreshNetpodVisual(ent);
    }

    private void OnNetpodShutdown(Entity<PirateNetpodComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.Occupant is { } owner && TryComp<PirateBitrunningSessionComponent>(owner, out var session))
            EndSession(owner, session, causeDamage: true);

        if (ent.Comp.Overlay is { } overlay && !TerminatingOrDeleted(overlay))
            QueueDel(overlay);

        ent.Comp.Overlay = null;
    }

    private void EnsureNetpodOverlay(Entity<PirateNetpodComponent> ent)
    {
        if (ent.Comp.Overlay is { } existing && Exists(existing))
            return;

        ent.Comp.Overlay = SpawnAttachedTo("PirateNetpodOverlay", new EntityCoordinates(ent.Owner, Vector2.Zero));
    }

    private void OnStrapAttempt(Entity<PirateNetpodComponent> ent, ref StrapAttemptEvent args)
    {
        if (args.Cancelled)
            return;

        var user = args.Buckle.Owner;
        string? error = null;
        if (!ent.Comp.IsOpen || ent.Comp.Occupant != null || args.User != user || !HasComp<HumanoidAppearanceComponent>(user) ||
            !_mobState.IsAlive(user) || HasComp<PirateBitrunningSessionComponent>(user) ||
            !_playerManager.TryGetSessionByEntity(user, out _) ||
            !_mind.TryGetMind(user, out _, out var mind) || mind.IsVisitingEntity)
            error = "pirate-bitrunner-netpod-invalid-occupant";
        else if (!this.IsPowered(ent.Owner, EntityManager))
            error = "pirate-bitrunner-netpod-no-power";
        else if (!CanEnter(ent.Owner))
            error = "pirate-bitrunner-netpod-nothing-loaded";

        if (error == null)
            return;

        args.Cancelled = true;
        if (args.Popup && args.User is { } actor)
            _popup.PopupEntity(Loc.GetString(error), ent.Owner, actor, PopupType.SmallCaution);
    }

    private void OnNetpodStrapped(Entity<PirateNetpodComponent> ent, ref StrappedEvent args)
    {
        var user = args.Buckle.Owner;
        // Reevaluate an existing contact if the player was pressed against the pod when they entered.
        _physics.RegenerateContacts(user);
        EnsureComp<PirateActiveNetpodComponent>(ent);
        ent.Comp.OpeningEnd = null;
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

        if (!_doAfter.TryStartDoAfter(doAfter, out ent.Comp.EnterDoAfterId))
        {
            // Unbuckle only after SharedBuckleSystem has finished the strap event.
            ent.Comp.EnterDoAfterId = null;
            ent.Comp.AutoDisconnectEnd = _timing.CurTime;
        }
    }

    private void OnNetpodUnstrapped(Entity<PirateNetpodComponent> ent, ref UnstrappedEvent args)
    {
        var user = args.Buckle.Owner;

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

        // CanUnbuckle also runs when listing verbs. Only prying actually interrupts a session.
        args.Cancelled = true;
    }

    private void OnEnterDoAfter(Entity<PirateNetpodComponent> ent, ref PirateNetpodEnterDoAfterEvent args)
    {
        var user = args.User;
        if (ent.Comp.Occupant != user || args.DoAfter.Id != ent.Comp.EnterDoAfterId)
            return;

        ent.Comp.EnterDoAfterId = null;
        if (args.Cancelled || args.Handled || !_mobState.IsAlive(user) ||
            !TryComp<BuckleComponent>(user, out var buckle) || buckle.BuckledTo != ent.Owner ||
            !_playerManager.TryGetSessionByEntity(user, out var player) ||
            !_mind.TryGetMind(user, out var mindId, out var mind) || mind.UserId != player.UserId ||
            mind.OwnedEntity != user || mind.IsVisitingEntity ||
            !this.IsPowered(ent.Owner, EntityManager) || !CanEnter(ent.Owner) ||
            _domain == null || ActiveConsole is not { } console)
        {
            OpenPod(ent);
            return;
        }

        args.Handled = true;
        var returning = _standby.Remove(mindId, out var avatar) && IsStandbyAvatar(avatar) &&
            !_mind.TryGetMind(avatar, out _, out _) && !HasComp<VisitingMindComponent>(avatar);
        if (!returning)
        {
            if (!TryGetSpawn(out var spawn))
            {
                _popup.PopupEntity(Loc.GetString("pirate-bitrunner-no-attempts"), user, user, PopupType.SmallCaution);
                OpenPod(ent);
                return;
            }

            avatar = _stationSpawning.SpawnPlayerMob(spawn, null, null, null);
            _profiles.ApplyAppearance(user, avatar);
            _stationSpawning.EquipStartingGear(avatar, _domain.Gear);
            _profiles.ApplyWardrobe(user, avatar, _domain.Gear);
            if (_inventory.TryGetSlotEntity(avatar, "id", out var idUid) &&
                TryComp<IdCardComponent>(idUid, out var idCard))
                _idCards.TryChangeFullName(idUid.Value, MetaData(avatar).EntityName, idCard);
            var meter = SpawnAttachedTo("PirateBitrunningHostMeter", spawn);
            _inventory.TryEquip(avatar, meter, "belt", silent: true, force: true);
            _disks.LoadAvatarGear(user, avatar);
            if (HasComp<PirateBitrunningDodgeComponent>(user))
                EnsureComp<PirateBitrunningDodgeComponent>(avatar);
        }

        var bitSession = EnsureComp<PirateBitrunningSessionComponent>(user);
        bitSession.Console = console;
        bitSession.Avatar = avatar;
        bitSession.Netpod = ent.Owner;
        bitSession.Mind = mindId;
        // A returning avatar may still be standing on the exit.
        if (returning)
            bitSession.NextExitAttempt = _timing.CurTime + TimeSpan.FromSeconds(5);
        EnsureComp<PirateBitrunningAvatarComponent>(avatar).OwnerBody = user;
        EnsureComp<PirateBitrunningCombatantComponent>(avatar);

        // Keep the real mind and its roles on the body. Visiting also supports reconnects.
        PlayLocalSound(user, SubmergeSound, SubmergeParams);
        _mind.Visit(mindId, avatar, mind);
        if (mind.VisitingEntity != avatar)
        {
            EndSession(user, bitSession, causeDamage: false);
            _popup.PopupEntity(Loc.GetString("pirate-bitrunner-netpod-failed"), user, user, PopupType.SmallCaution);
            return;
        }

        if (TryComp<FlammableComponent>(user, out var flammable))
            _flammable.Extinguish(user, flammable);

        if (_domain.Id is "psyker_shuffle" or "psyker_zombies")
            EnsureComp<PirateBitrunningEcholocationComponent>(avatar);

        _threats.WakeDomain();
        _objectives.ShowObjective(avatar);
        ApplyStaticVision(avatar, ent.Comp.EnterStaticVisionTime);
        ApplyTemporaryBlindness(avatar, ent.Comp.EnterBlindTime);
        ApplyScreenEffect(avatar, ent.Comp.EnterScreenEffectTime, returning: false);
        PlayLocalSound(avatar, BlinkSound, BlinkParams);
        ent.Comp.Connected = true;
        ent.Comp.NextHeal = _timing.CurTime + TimeSpan.FromSeconds(1);
        RefreshNetpodVisual(ent);
        RaiseLocalEvent(new PirateQuantumConsoleUpdateEvent());
    }

    private void OnNetpodInteractUsing(Entity<PirateNetpodComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !_tool.HasQuality(args.Used, PryingQuality))
            return;

        if (ent.Comp.Occupant is not { } occupant || Deleted(occupant))
            return;

        args.Handled = true;

        if (ent.Comp.Connected && TryComp<PirateBitrunningSessionComponent>(occupant, out var session))
        {
            NotifyAvatar(session.Avatar, "pirate-bitrunner-netpod-pry-alert");
        }

        _audio.PlayPvs(PryingSound, ent.Owner);
        _tool.UseTool(args.Used, args.User, ent.Owner, ent.Comp.PryTime, PryingQuality, new PirateNetpodPriedDoAfterEvent(GetNetEntity(occupant)));
    }

    private void OnPriedDoAfter(Entity<PirateNetpodComponent> ent, ref PirateNetpodPriedDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled)
            return;

        args.Handled = true;

        if (ent.Comp.Occupant is not { } occupant || Deleted(occupant) || args.Occupant != GetNetEntity(occupant))
            return;

        if (ent.Comp.Connected && HasComp<PirateBitrunningSessionComponent>(occupant))
            ForceDisconnect(ent, occupant);
        else
            OpenPod(ent);
    }

    private void OnNetpodPowerChanged(Entity<PirateNetpodComponent> ent, ref PowerChangedEvent args)
    {
        if (args.Powered || ent.Comp.IsOpen)
        {
            RefreshNetpodVisual(ent);
            return;
        }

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

        if (!TryComp<PirateBitrunningAvatarComponent>(args.User, out var avatar) ||
            !TryComp<PirateBitrunningSessionComponent>(avatar.OwnerBody, out var session) ||
            session.Avatar != args.User || session.ExitDoAfterId != args.DoAfter.Id)
            return;

        session.ExitDoAfterId = null;
        if (!args.Cancelled && TryComp<PirateNetpodComponent>(session.Netpod, out var pod) &&
            InDomainRange(args.User, ent.Owner, pod.ExitRadius))
            EndSession(avatar.OwnerBody, session, causeDamage: false, standby: true);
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
            netpod.Comp.EnterDoAfterId = null;
            _doAfter.Cancel(id);
        }

        netpod.Comp.ClosingEnd = null;
        netpod.Comp.AutoDisconnectEnd = null;
        netpod.Comp.Occupant = null;
        netpod.Comp.Connected = false;
        netpod.Comp.IsOpen = true;
        netpod.Comp.OpeningEnd = _timing.CurTime + netpod.Comp.OpeningTime;
        SetNetpodState(netpod, PirateNetpodState.Opening);
        _audio.PlayPvs(TramOpenSound, netpod.Owner, TramParams);

        if (!ejectOccupant || occupant is not { } user || TerminatingOrDeleted(user))
            return;

        if (TryComp<BuckleComponent>(user, out var buckle) && buckle.BuckledTo == netpod.Owner)
            _buckle.Unbuckle((user, buckle), null);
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

    internal float? HealthPercent(EntityUid target, DamageableComponent? damage)
    {
        if (damage == null)
            return null;
        if (damage.TotalDamage == FixedPoint2.Zero)
            return 100f;

        var maximum = TryComp<MobThresholdsComponent>(target, out var thresholds) &&
                      _threshold.TryGetIncapThreshold(target, out var limit, thresholds) && limit.Value > 0
            ? limit.Value.Float()
            : 100f;
        var vital = _threshold.CheckVitalDamage(target, damage);
        return Math.Clamp(100f * (1f - vital.Float() / maximum), -100f, 100f);
    }

    private void OnHostCheck(Entity<PirateBitrunningHostMeterComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        var user = args.User;
        if (!TryComp<PirateBitrunningAvatarComponent>(user, out var avatar) ||
            !TryComp<PirateBitrunningSessionComponent>(avatar.OwnerBody, out var session) ||
            session.Ending || session.Avatar != user)
        {
            _popup.PopupEntity(Loc.GetString("pirate-bitrunner-host-data-not-recognized"), user, user);
            return;
        }

        if (!TryComp<DamageableComponent>(avatar.OwnerBody, out var body) ||
            HealthPercent(avatar.OwnerBody, body) is not { } health)
        {
            _popup.PopupEntity(Loc.GetString("pirate-bitrunner-host-not-recognized"), user, user);
            return;
        }

        var percent = (int) MathF.Round(health);
        _popup.PopupEntity(Loc.GetString("pirate-bitrunner-host-health", ("health", percent)), user, user);
    }

    private void OnPodDamage(Entity<PirateNetpodComponent> ent, ref DamageChangedEvent args)
    {
        if (!args.DamageIncreased || args.DamageDelta == null || args.Damageable.TotalDamage < 150 ||
            args.Damageable.TotalDamage - args.DamageDelta.GetTotal() >= 150 || ent.Comp.Occupant is not { } body ||
            !TryComp<PirateBitrunningSessionComponent>(body, out var session) || session.Netpod != ent.Owner)
            return;

        NotifyAvatar(session.Avatar, "pirate-bitrunner-netpod-damaged");
    }

    private void OnAvatarDamage(Entity<PirateBitrunningAvatarComponent> ent, ref DamageChangedEvent args)
    {
        RaiseLocalEvent(new PirateQuantumAvatarHealthChangedEvent());
        var body = ent.Comp.OwnerBody;
        if (!args.DamageIncreased || args.DamageDelta == null || TerminatingOrDeleted(body) ||
            !TryComp<PirateBitrunningSessionComponent>(body, out var session) || session.Ending ||
            session.Avatar != ent.Owner)
            return;

        // /tg/ links actual injuries to the runner, excluding stamina and oxygen loss.
        var injury = DamageSpecifier.GetPositive(args.DamageDelta);
        injury.DamageDict.Remove("Asphyxiation");
        injury.DamageDict.Remove("Bloodloss");
        injury.DamageDict.Remove("Stamina");
        if (injury.Empty)
            return;

        _injured.Add(session.Mind);
        // Only walk the pilot's vital parts if the total could reach the death threshold.
        var incoming = injury.GetTotal();
        if (_threshold.TryGetDeadThreshold(body, out var threshold) &&
            TryComp<DamageableComponent>(body, out var damage) &&
            damage.TotalDamage + incoming >= threshold.Value &&
            _threshold.CheckVitalDamage(body, damage) + incoming >= threshold.Value)
        {
            EndSession(body, session, causeDamage: true);
            return;
        }

        // The connection transmits pain, but a virtual hit cannot open a physical wound.
        foreach (var type in injury.DamageDict.Keys)
            injury.WoundSeverityMultipliers[type] = FixedPoint2.Zero;
        _damageable.TryChangeDamage(body, injury, ignoreResistances: true, ignoreGlobalModifiers: true);
    }

    private void OnAvatarPolymorphed(Entity<PirateBitrunningAvatarComponent> ent, ref PolymorphedEvent args)
    {
        var owner = ent.Comp.OwnerBody;
        if (ent.Owner != args.OldEntity || !TryComp<PirateBitrunningSessionComponent>(owner, out var session) ||
            session.Avatar != ent.Owner || !TryComp<VisitingMindComponent>(ent, out var visit) ||
            visit.MindId != session.Mind || !TryComp<MindComponent>(session.Mind, out var mind))
            return;

        session.Avatar = args.NewEntity;
        if (session.ExitDoAfterId is { } exit)
        {
            session.ExitDoAfterId = null;
            _doAfter.Cancel(exit);
        }

        EnsureComp<PirateBitrunningAvatarComponent>(args.NewEntity).OwnerBody = owner;
        RemComp<PirateBitrunningCombatantComponent>(ent.Owner);
        EnsureComp<PirateBitrunningCombatantComponent>(args.NewEntity);
        if (RemComp<PirateBitrunningEcholocationComponent>(ent.Owner))
            EnsureComp<PirateBitrunningEcholocationComponent>(args.NewEntity);
        _mind.MoveVisitingEntity(ent, args.NewEntity, visit, mind);
        Dirty(session.Mind, mind);
        RemCompDeferred<VisitingMindComponent>(ent);
        RemCompDeferred<PirateBitrunningAvatarComponent>(ent);
        if (mind.UserId is { } user && _playerManager.TryGetSessionById(user, out var player))
            _playerManager.SetAttachedEntity(player, args.NewEntity);

        if (!session.Ending)
            RaiseLocalEvent(new PirateQuantumConsoleUpdateEvent());
    }

    // Moving a dead avatar can trigger ghosting before the next netpod update.
    private void OnGhostAttempt(GhostAttemptHandleEvent args)
    {
        if (args.Handled || args.Mind.VisitingEntity is not { } avatar ||
            args.Mind.OwnedEntity is not { } body || !TryComp<PirateBitrunningSessionComponent>(body, out var session) ||
            session.Avatar != avatar)
            return;

        args.Handled = args.Result = true;
        if (_mobState.IsAlive(body))
            args.Mind.TimeOfDeath = null;
        EndSession(body, session, causeDamage: true);
    }

    // BrainSystem also finds visiting minds. A simulated organ must never acquire the player's real mind.
    private void OnAvatarBrainRemoved(Entity<PirateBitrunningAvatarComponent> ent, ref BeforeBrainRemovedEvent args)
    {
        args.Blocked = true;
        if (TryComp<PirateBitrunningSessionComponent>(ent.Comp.OwnerBody, out var session) && session.Avatar == ent.Owner)
            EndSession(ent.Comp.OwnerBody, session, causeDamage: true);
    }

    private void OnAvatarBrainAdded(Entity<PirateBitrunningAvatarComponent> ent, ref BeforeBrainAddedEvent args)
        => args.Blocked = true;

    private void OnBodyDeleted(Entity<PirateBitrunningSessionComponent> ent, ref EntityTerminatingEvent args)
        => EndSession(ent.Owner, ent.Comp, causeDamage: false);

    private void OnAvatarDeleted(Entity<PirateBitrunningAvatarComponent> ent, ref EntityTerminatingEvent args)
    {
        if (TryComp<PirateBitrunningSessionComponent>(ent.Comp.OwnerBody, out var session) && session.Avatar == ent.Owner)
            EndSession(ent.Comp.OwnerBody, session, causeDamage: true);
    }

    private void EndSession(EntityUid owner, PirateBitrunningSessionComponent session, bool causeDamage, bool standby = false)
    {
        if (session.Ending)
            return;

        session.Ending = true;
        if (IsAvailable(session.Avatar) && HasComp<PolymorphedEntityComponent>(session.Avatar))
            _polymorph.Revert(session.Avatar);

        if (TryComp<MindComponent>(session.Mind, out var mind) && mind.VisitingEntity == session.Avatar)
            _mind.UnVisit(session.Mind, mind);

        if (standby && !_completed && IsAvailable(session.Avatar) && _mobState.IsAlive(session.Avatar) &&
            Transform(session.Avatar).GridUid == _grid && !HasComp<PolymorphedEntityComponent>(session.Avatar))
        {
            RemComp<PirateBitrunningAvatarComponent>(session.Avatar);
            RemComp<PirateBitrunningCombatantComponent>(session.Avatar);
            RemComp<PirateBitrunningEcholocationComponent>(session.Avatar);
            _standby[session.Mind] = session.Avatar;
        }
        else if (!TerminatingOrDeleted(session.Avatar))
            QueueDel(session.Avatar);

        if (!TerminatingOrDeleted(owner))
            RemComp<PirateBitrunningSessionComponent>(owner);

        if (!TerminatingOrDeleted(session.Netpod) && TryComp<PirateNetpodComponent>(session.Netpod, out var pod) &&
            pod.Occupant == owner)
            DisconnectOccupant((session.Netpod, pod), owner, causeDamage);

        if (ActiveConsole != null)
            RaiseLocalEvent(new PirateQuantumConsoleUpdateEvent());
    }

    private void DisconnectOccupant(Entity<PirateNetpodComponent> netpod, EntityUid occupant, bool causeDamage)
    {
        netpod.Comp.Connected = false;

        if (TerminatingOrDeleted(occupant) || _mobState.IsDead(occupant))
        {
            OpenPod(netpod);
            return;
        }

        ApplyScreenEffect(occupant, netpod.Comp.DisconnectScreenEffectTime, returning: true);
        PlayLocalSound(occupant, BlinkSound, BlinkParams);
        ApplyStaticVision(occupant, netpod.Comp.DisconnectStaticVisionTime);
        ApplyTemporaryBlindness(occupant, netpod.Comp.DisconnectBlindTime);
        _stun.TryUpdateParalyzeDuration(occupant, netpod.Comp.DisconnectStunTime);

        if (causeDamage)
            ApplyDisconnectDamage(occupant);

        if (!this.IsPowered(netpod.Owner, EntityManager) || !TryComp<BuckleComponent>(occupant, out var buckle) ||
            buckle.BuckledTo != netpod.Owner)
        {
            OpenPod(netpod);
            return;
        }

        var healTime = netpod.Comp.DisconnectFullHealthTime;
        if (TryComp<DamageableComponent>(occupant, out var damageable) && damageable.TotalDamage > FixedPoint2.Zero)
            healTime = netpod.Comp.DisconnectHealTime;

        netpod.Comp.AutoDisconnectEnd = _timing.CurTime + healTime;
        RefreshNetpodVisual(netpod);
    }

    private void ApplyDisconnectDamage(EntityUid occupant)
    {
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
                    { "Blunt", FixedPoint2.New(40 * (1 - _servoBonus)) },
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
        _bloodstream.TryModifyBloodLevel(occupant, FixedPoint2.New(bloodPerSecond));
        if (!TryComp<DamageableComponent>(occupant, out var damage) || damage.TotalDamage <= FixedPoint2.Zero)
            return;

        foreach (var groupId in HealGroups)
        {
            if (damage.DamagePerGroup.TryGetValue(groupId, out var total) && total > 0)
                _damageable.HealEvenly((occupant, damage), -FixedPoint2.New(perSecond), groupId);
        }
    }

    private void ApplyStaticVision(EntityUid uid, TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
            return;

        _status.TryUpdateStatusEffectDuration(uid, "StatusEffectBlurryVision", duration);
    }

    private void ApplyTemporaryBlindness(EntityUid uid, TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
            return;

        _status.TryUpdateStatusEffectDuration(uid, "StatusEffectBlindness", duration);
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
}
