// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Power.EntitySystems;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Events;
using Content.Server.Station.Systems;
using Content.Shared._Pirate.ZLevels.Core.Components; // Pirate: multiz
using Content.Shared._NF.Shuttles.Events;
using Content.Shared._Pirate.Shuttles.BUIStates; // Pirate - replay memory optimization.
using Content.Shared.ActionBlocker;
using Content.Shared.Alert;
using Content.Shared.Popups;
using Content.Shared.Shuttles.BUIStates;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Events;
using Content.Shared.Shuttles.Systems;
using Content.Shared.Tag;
using Content.Shared.Movement.Systems;
using Content.Shared.Power;
using Content.Shared.Shuttles.UI.MapObjects;
using Content.Shared.Timing;
using Robust.Server.GameObjects;
using Robust.Shared.Collections;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Utility;
using Content.Shared.UserInterface;
using Robust.Shared.Prototypes;

namespace Content.Server.Shuttles.Systems;

public sealed partial class ShuttleConsoleSystem : SharedShuttleConsoleSystem
{
    [Dependency] private readonly SharedMapSystem _mapSystem = default!;
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly AlertsSystem _alertsSystem = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly ShuttleSystem _shuttle = default!;
    [Dependency] private readonly StationSystem _station = default!;
    [Dependency] private readonly TagSystem _tags = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;
    [Dependency] private readonly SharedContentEyeSystem _eyeSystem = default!;

    [Dependency] private readonly _Lavaland.Shuttles.Systems.DockingConsoleSystem _dockingConsole = default!; // Lavaland Change: FTL

    [Dependency] private readonly _Pirate.ZLevels.Shuttles.CEZShuttleTraversalSystem _ztravel = default!; // Pirate: multiz

    private EntityQuery<MetaDataComponent> _metaQuery;
    private EntityQuery<TransformComponent> _xformQuery;

    private readonly HashSet<Entity<ShuttleConsoleComponent>> _consoles = new();

    private static readonly ProtoId<TagPrototype> CanPilotTag = "CanPilot";

    public override void Initialize()
    {
        base.Initialize();

        _metaQuery = GetEntityQuery<MetaDataComponent>();
        _xformQuery = GetEntityQuery<TransformComponent>();

        InitializeNf(); // Frontier
        InitializeRemoteHelms(); // Pirate

        SubscribeLocalEvent<ShuttleConsoleComponent, ComponentShutdown>(OnConsoleShutdown);
        SubscribeLocalEvent<ShuttleConsoleComponent, PowerChangedEvent>(OnConsolePowerChange);
        SubscribeLocalEvent<ShuttleConsoleComponent, AnchorStateChangedEvent>(OnConsoleAnchorChange);
        SubscribeLocalEvent<ShuttleConsoleComponent, AfterActivatableUIOpenEvent>(OnConsoleUIOpenAttempt);
        Subs.BuiEvents<ShuttleConsoleComponent>(ShuttleConsoleUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnConsoleUIOpened);
            subs.Event<ShuttleConsoleFTLBeaconMessage>(OnBeaconFTLMessage);
            subs.Event<ShuttleConsoleFTLPositionMessage>(OnPositionFTLMessage);
            #region Pirate: multiz
            subs.Event<Content.Shared._Pirate.ZLevels.Shuttles.CEShuttleConsoleFlyUpMessage>(OnConsoleFlyUp);
            subs.Event<Content.Shared._Pirate.ZLevels.Shuttles.CEShuttleConsoleFlyDownMessage>(OnConsoleFlyDown);
            #endregion
            subs.Event<BoundUIClosedEvent>(OnConsoleUIClose);
        });

        SubscribeLocalEvent<DroneConsoleComponent, ConsoleShuttleEvent>(OnCargoGetConsole);
        SubscribeLocalEvent<DroneConsoleComponent, AfterActivatableUIOpenEvent>(OnDronePilotConsoleOpen);
        Subs.BuiEvents<DroneConsoleComponent>(ShuttleConsoleUiKey.Key, subs =>
        {
            subs.Event<BoundUIClosedEvent>(OnDronePilotConsoleClose);
        });

        SubscribeLocalEvent<DockEvent>(OnDock);
        SubscribeLocalEvent<UndockEvent>(OnUndock);

        SubscribeLocalEvent<PilotComponent, ComponentGetState>(OnGetState);
        SubscribeLocalEvent<PilotComponent, StopPilotingAlertEvent>(OnStopPilotingAlert);

        SubscribeLocalEvent<FTLDestinationComponent, ComponentStartup>(OnFtlDestStartup);
        SubscribeLocalEvent<FTLDestinationComponent, ComponentShutdown>(OnFtlDestShutdown);

        InitializeFTL();
    }

    private void OnFtlDestStartup(EntityUid uid, FTLDestinationComponent component, ComponentStartup args)
    {
        RefreshShuttleConsoles();
    }

    private void OnFtlDestShutdown(EntityUid uid, FTLDestinationComponent component, ref ComponentShutdown args)
    {
        RefreshShuttleConsoles();
    }

    private void OnDock(DockEvent ev)
    {
        RefreshShuttleConsoles();
    }

    private void OnUndock(UndockEvent ev)
    {
        RefreshShuttleConsoles();
    }

    /// <summary>
    /// Refreshes all the shuttle console data for a particular grid.
    /// </summary>
    public void RefreshShuttleConsoles(EntityUid gridUid)
    {
        _consoles.Clear();
        DockingInterfaceState? dockState = null;
        DockingPortStates? dockingPortStates = null;

        #region Pirate: multiz
        // Refresh linked deck consoles with the root shuttle.
        var refreshGridUids = new ValueList<EntityUid>();
        refreshGridUids.Add(gridUid);

        if (TryComp<CEZLinkedGridComponent>(gridUid, out var linked))
        {
            foreach (var (_, peerGridUid) in linked.PeerGrids)
            {
                refreshGridUids.Add(peerGridUid);
            }
        }

        foreach (var refreshGridUid in refreshGridUids)
        {
            if (!Exists(refreshGridUid))
                continue;

            _lookup.GetChildEntities(refreshGridUid, _consoles);
            _dockingConsole.UpdateConsolesUsing(refreshGridUid); // Lavaland Change: FTL
        }
        #endregion

        foreach (var entity in _consoles)
        {
            UpdateState(entity, ref dockState, ref dockingPortStates);
            UpdateLinkedRemotes(entity, ref dockState, ref dockingPortStates); // Pirate
        }
    }

    /// <summary>
    /// Refreshes all of the data for shuttle consoles.
    /// </summary>
    public void RefreshShuttleConsoles()
    {
        var query = AllEntityQuery<ShuttleConsoleComponent>();
        DockingInterfaceState? dockState = null;
        DockingPortStates? dockingPortStates = null;

        while (query.MoveNext(out var uid, out _))
        {
            UpdateState(uid, ref dockState, ref dockingPortStates);
        }
    }

    /// <summary>
    /// Stop piloting if the window is closed.
    /// </summary>
    private void OnConsoleUIClose(EntityUid uid, ShuttleConsoleComponent component, BoundUIClosedEvent args)
    {
        if ((ShuttleConsoleUiKey)args.UiKey != ShuttleConsoleUiKey.Key)
            return;

        // Pirate: closing a stale console must not remove the pilot from a different one.
        if (TryComp<PilotComponent>(args.Actor, out var pilot) && pilot.Console == uid)
            RemovePilot(args.Actor, pilot);

        // Pirate: do not retain a large shuttle state in replay/PVS after the last viewer closes the UI.
        if (!_ui.IsUiOpen(uid, ShuttleConsoleUiKey.Key))
            _ui.SetUiState(uid, ShuttleConsoleUiKey.Key, null);
    }

    private void OnConsoleUIOpened(EntityUid uid, ShuttleConsoleComponent component, BoundUIOpenedEvent args)
    {
        if (!CanOpenRemote(uid, args.Actor)) // Pirate
        {
            _ui.CloseUi(uid, ShuttleConsoleUiKey.Key, args.Actor);
            return;
        }

        DockingInterfaceState? dockState = null;
        DockingPortStates? dockingPortStates = null;
        UpdateState(uid, ref dockState, ref dockingPortStates);
    }

    private void OnConsoleUIOpenAttempt(EntityUid uid, ShuttleConsoleComponent component,
        AfterActivatableUIOpenEvent args)
    {
        if (!_ui.IsUiOpen(uid, ShuttleConsoleUiKey.Key, args.User)) // Pirate
            return;

        if (!TryPilot(args.User, uid) && IsLinkedRemote(uid)) // Pirate
            _ui.CloseUi(uid, ShuttleConsoleUiKey.Key, args.User);
    }

    private void OnConsoleAnchorChange(EntityUid uid, ShuttleConsoleComponent component,
        ref AnchorStateChangedEvent args)
    {
        if (!args.Anchored) // Pirate
            DisconnectRemoteHelms(uid);

        DockingInterfaceState? dockState = null;
        DockingPortStates? dockingPortStates = null;
        UpdateState(uid, ref dockState, ref dockingPortStates);
    }

    private void OnConsolePowerChange(EntityUid uid, ShuttleConsoleComponent component, ref PowerChangedEvent args)
    {
        DockingInterfaceState? dockState = null;
        DockingPortStates? dockingPortStates = null;
        UpdateState(uid, ref dockState, ref dockingPortStates);
        if (!args.Powered) // Pirate
            StopRemoteHelms(uid);

        if (!IsLinkedRemote(uid)) // Pirate: a remote does not control its host grid.
            _shuttle.NfSetPowered(uid, component, args.Powered); // Frontier
    }

    private bool TryPilot(EntityUid user, EntityUid uid)
    {
        if (!_tags.HasTag(user, CanPilotTag) ||
            !TryComp<ShuttleConsoleComponent>(uid, out var component) ||
            !this.IsPowered(uid, EntityManager) ||
            !Transform(uid).Anchored ||
            !_blocker.CanInteract(user, uid))
        {
            return false;
        }

        var pilotComponent = EnsureComp<PilotComponent>(user);
        var console = pilotComponent.Console;

        if (console != null)
        {
            RemovePilot(user, pilotComponent);

            if (console == uid)
                return false;

            // Pirate: RemovePilot also removed the component.
            EnsureComp<PilotComponent>(user);
        }

        AddPilot(uid, user, component);
        return true;
    }

    private void OnGetState(EntityUid uid, PilotComponent component, ref ComponentGetState args)
    {
        args.State = new PilotComponentState(GetNetEntity(component.Console));
    }

    private void OnStopPilotingAlert(Entity<PilotComponent> ent, ref StopPilotingAlertEvent args)
    {
        if (ent.Comp.Console != null)
        {
            RemovePilot(ent, ent);
        }
    }

    /// <summary>
    /// Returns the position and angle of all dockingcomponents.
    /// </summary>
    public Dictionary<NetEntity, List<DockingPortState>> GetAllDocks()
    {
        // TODO: NEED TO MAKE SURE THIS UPDATES ON ANCHORING CHANGES!
        var result = new Dictionary<NetEntity, List<DockingPortState>>();
        var query = AllEntityQuery<DockingComponent, TransformComponent, MetaDataComponent>();

        while (query.MoveNext(out var uid, out var comp, out var xform, out var metadata))
        {
            if (xform.ParentUid != xform.GridUid)
                continue;

            #region Pirate: multiz
            // Ignore docks being deleted during refresh events.
            if (metadata.EntityLifeStage >= EntityLifeStage.Terminating)
                continue;
            #endregion

            var gridDocks = result.GetOrNew(GetNetEntity(xform.GridUid.Value));

            var state = new DockingPortState()
            {
                Name = metadata.EntityName,
                Coordinates = GetNetCoordinates(xform.Coordinates),
                Angle = xform.LocalRotation,
                Entity = GetNetEntity(uid),
                GridDockedWith =
                    _xformQuery.TryGetComponent(comp.DockedWith, out var otherDockXform) ?
                    GetNetEntity(otherDockXform.GridUid) :
                    null,
                Color = comp.RadarColor,
                HighlightedColor = comp.HighlightedRadarColor
            };

            gridDocks.Add(state);
        }

        return result;
    }

    private void UpdateState(
        EntityUid consoleUid,
        ref DockingInterfaceState? dockState,
        ref DockingPortStates? dockingPortStates)
    {
        // Pirate: BUI state is only useful while a console is open; avoid retaining it in replays otherwise.
        if (!_ui.IsUiOpen(consoleUid, ShuttleConsoleUiKey.Key))
            return;

        EntityUid? entity = consoleUid;

        var getShuttleEv = new ConsoleShuttleEvent
        {
            Console = entity,
        };

        RaiseLocalEvent(entity.Value, ref getShuttleEv);
        entity = getShuttleEv.Console;

        TryComp(entity, out TransformComponent? consoleXform);
        var shuttleGridUid = consoleXform?.GridUid;
        #region Pirate: multiz
        // Deck consoles display root shuttle FTL state.
        EntityUid? ftlStateGridUid = shuttleGridUid != null
            ? _shuttle.ResolveFTLShuttle(shuttleGridUid.Value)
            : null;
        #endregion

        NavInterfaceState navState;
        ShuttleMapInterfaceState mapState;
        dockState ??= GetDockState();
        dockingPortStates ??= GetDockingPortStates();

        if (shuttleGridUid != null && entity != null)
        {
            navState = GetNavState(entity.Value);
            mapState = GetMapState(ftlStateGridUid ?? shuttleGridUid.Value); // Pirate: multiz
        }
        else
        {
            navState = new NavInterfaceState(0f, null, null, InertiaDampeningMode.Dampen); // Frontier
            mapState = new ShuttleMapInterfaceState(
                FTLState.Invalid,
                default,
                new List<ShuttleBeaconObject>(),
                new List<ShuttleExclusionObject>());
        }

        if (_ui.HasUi(consoleUid, ShuttleConsoleUiKey.Key))
        {
            _ui.SetUiState(consoleUid,
                ShuttleConsoleUiKey.Key,
                new ShuttleBoundUserInterfaceState(navState, mapState, dockState, dockingPortStates));
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var toRemove = new ValueList<(EntityUid, PilotComponent)>();
        var query = EntityQueryEnumerator<PilotComponent>();

        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.Console == null)
                continue;

            if (!_blocker.CanInteract(uid, comp.Console) ||
                !CanContinueRemoteFlight(comp.Console.Value, uid)) // Pirate
            {
                toRemove.Add((uid, comp));
            }
        }

        foreach (var (uid, comp) in toRemove)
        {
            RemovePilot(uid, comp);
        }
    }

    protected override void HandlePilotShutdown(EntityUid uid, PilotComponent component, ref ComponentShutdown args)
    {
        base.HandlePilotShutdown(uid, component, ref args);
        RemovePilot(uid, component);
    }

    private void OnConsoleShutdown(EntityUid uid, ShuttleConsoleComponent component, ref ComponentShutdown args)
    {
        ClearPilots(component);
    }

    public void AddPilot(EntityUid uid, EntityUid entity, ShuttleConsoleComponent component)
    {
        if (!TryComp(entity, out PilotComponent? pilotComponent)
        || component.SubscribedPilots.Contains(entity))
        {
            return;
        }

        _eyeSystem.SetZoom(entity, component.Zoom, ignoreLimits: true);

        component.SubscribedPilots.Add(entity);

        _alertsSystem.ShowAlert(entity, pilotComponent.PilotingAlert);

        pilotComponent.Console = uid;
        ActionBlockerSystem.UpdateCanMove(entity);
        pilotComponent.Position = Comp<TransformComponent>(entity).Coordinates;
        Dirty(entity, pilotComponent);
    }

    public void RemovePilot(EntityUid pilotUid, PilotComponent pilotComponent)
    {
        var console = pilotComponent.Console;

        if (!TryComp<ShuttleConsoleComponent>(console, out var helm))
            return;

        pilotComponent.Console = null;
        pilotComponent.Position = null;
        _eyeSystem.ResetZoom(pilotUid);
        if (IsLinkedRemote(console.Value)) // Pirate: also close on alert, lost access or interaction.
            _ui.CloseUi(console.Value, ShuttleConsoleUiKey.Key, pilotUid);

        if (!helm.SubscribedPilots.Remove(pilotUid))
            return;

        _alertsSystem.ClearAlert(pilotUid, pilotComponent.PilotingAlert);

        _popup.PopupEntity(Loc.GetString("shuttle-pilot-end"), pilotUid, pilotUid);

        if (pilotComponent.LifeStage < ComponentLifeStage.Stopping)
            RemComp<PilotComponent>(pilotUid);
    }

    public void RemovePilot(EntityUid entity)
    {
        if (!TryComp(entity, out PilotComponent? pilotComponent))
            return;

        RemovePilot(entity, pilotComponent);
    }

    public void ClearPilots(ShuttleConsoleComponent component)
    {
        var query = GetEntityQuery<PilotComponent>();
        while (component.SubscribedPilots.TryGetValue(0, out var pilot))
        {
            if (query.TryGetComponent(pilot, out var pilotComponent))
                RemovePilot(pilot, pilotComponent);
        }
    }

    /// <summary>
    /// Specific for a particular shuttle.
    /// </summary>
    public NavInterfaceState GetNavState(Entity<RadarConsoleComponent?, TransformComponent?> entity)
    {
        if (!Resolve(entity, ref entity.Comp1, ref entity.Comp2, false))
            return new NavInterfaceState(SharedRadarConsoleSystem.DefaultMaxRange, null, null, InertiaDampeningMode.Dampen);

        return GetNavState(
            entity,
            entity.Comp2.Coordinates,
            entity.Comp2.LocalRotation);
    }

    public NavInterfaceState GetNavState(
        Entity<RadarConsoleComponent?, TransformComponent?> entity,
        EntityCoordinates coordinates,
        Angle angle)
    {
        if (!Resolve(entity, ref entity.Comp1, ref entity.Comp2, false))
            return new NavInterfaceState(SharedRadarConsoleSystem.DefaultMaxRange, GetNetCoordinates(coordinates), angle, InertiaDampeningMode.Dampen);

        return new NavInterfaceState(
            entity.Comp1.MaxRange,
            GetNetCoordinates(coordinates),
            angle,
            _shuttle.NfGetInertiaDampeningMode(entity)); // Frontier
    }

    public DockingPortStates GetDockingPortStates() => new(GetAllDocks()); // Pirate - replay memory optimization.

    /// <summary>
    /// Global for all shuttles.
    /// </summary>
    /// <returns></returns>
    public DockingInterfaceState GetDockState()
    {
        return new DockingInterfaceState(); // Pirate - docking data is sent through DockingPortStates.
    }

    /// <summary>
    /// Specific to a particular shuttle.
    /// </summary>
    public ShuttleMapInterfaceState GetMapState(Entity<FTLComponent?> shuttle)
    {
        FTLState ftlState = FTLState.Available;
        StartEndTime stateDuration = default;

        if (Resolve(shuttle, ref shuttle.Comp, false) && shuttle.Comp.LifeStage < ComponentLifeStage.Stopped)
        {
            ftlState = shuttle.Comp.State;
            stateDuration = _shuttle.GetStateTime(shuttle.Comp);
        }

        List<ShuttleBeaconObject>? beacons = null;
        List<ShuttleExclusionObject>? exclusions = null;
        GetBeacons(ref beacons);
        GetExclusions(ref exclusions);

        var mapState = new ShuttleMapInterfaceState(
            ftlState,
            stateDuration,
            beacons ?? new List<ShuttleBeaconObject>(),
            exclusions ?? new List<ShuttleExclusionObject>());

        _ztravel.WriteConsoleState(shuttle.Owner, mapState); // Pirate: multiz

        return mapState; // Pirate: multiz
    }
}
