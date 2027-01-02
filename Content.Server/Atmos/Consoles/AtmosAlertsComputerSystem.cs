// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Atmos.Monitor.Components;
using Content.Server.DeviceNetwork.Systems;
using Content.Server.Pinpointer;
using Content.Server.Power.Components;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.Consoles;
using Content.Shared.Atmos.Monitor;
using Content.Shared.Atmos.Monitor.Components;
using Content.Shared._Pirate.ZLevels.Core.Components; // Pirate: multiz
using Content.Shared._Pirate.ZLevels.Monitoring; // Pirate: multiz
using Content.Shared.DeviceNetwork.Components;
using Content.Shared.Pinpointer;
using Robust.Server.GameObjects;
using Robust.Shared.Map.Components;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace Content.Server.Atmos.Monitor.Systems;

public sealed partial class AtmosAlertsComputerSystem : SharedAtmosAlertsComputerSystem
{
    [Dependency] private readonly UserInterfaceSystem _userInterfaceSystem = default!;
    [Dependency] private readonly AirAlarmSystem _airAlarmSystem = default!;
    [Dependency] private readonly AtmosDeviceNetworkSystem _atmosDevNet = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly MapSystem _mapSystem = default!;
    [Dependency] private readonly TransformSystem _transformSystem = default!;
    [Dependency] private readonly NavMapSystem _navMapSystem = default!;
    [Dependency] private readonly DeviceListSystem _deviceListSystem = default!;

    private const float UpdateTime = 1.0f;

    // Note: this data does not need to be saved
    private float _updateTimer = 1.0f;
    private readonly Dictionary<EntityUid, EntityUid> _selectedMonitorGrids = new(); // Pirate: multiz

    public override void Initialize()
    {
        base.Initialize();

        // Console events
        SubscribeLocalEvent<AtmosAlertsComputerComponent, ComponentInit>(OnConsoleInit);
        SubscribeLocalEvent<AtmosAlertsComputerComponent, EntParentChangedMessage>(OnConsoleParentChanged);
        SubscribeLocalEvent<AtmosAlertsComputerComponent, AtmosAlertsComputerFocusChangeMessage>(OnFocusChangedMessage);
        SubscribeLocalEvent<AtmosAlertsComputerComponent, CEZMonitoringConsoleLevelSelectedMessage>(OnZLevelSelected); // Pirate: multiz
        SubscribeLocalEvent<AtmosAlertsComputerComponent, ComponentShutdown>(OnConsoleShutdown); // Pirate: multiz

        // Grid events
        SubscribeLocalEvent<GridSplitEvent>(OnGridSplit);

        // Alarm events
        SubscribeLocalEvent<AtmosAlertsDeviceComponent, EntityTerminatingEvent>(OnDeviceTerminatingEvent);
        SubscribeLocalEvent<AtmosAlertsDeviceComponent, AnchorStateChangedEvent>(OnDeviceAnchorChanged);
    }

    #region Event handling

    private void OnConsoleInit(EntityUid uid, AtmosAlertsComputerComponent component, ComponentInit args)
    {
        InitalizeConsole(uid, component);
    }

    private void OnConsoleParentChanged(EntityUid uid, AtmosAlertsComputerComponent component, EntParentChangedMessage args)
    {
        InitalizeConsole(uid, component);
    }

    #region Pirate: multiz
    private void OnConsoleShutdown(EntityUid uid, AtmosAlertsComputerComponent component, ref ComponentShutdown args) // Pirate: engine event compatibility
    {
        _selectedMonitorGrids.Remove(uid);
    }

    private void OnZLevelSelected(EntityUid uid, AtmosAlertsComputerComponent component, CEZMonitoringConsoleLevelSelectedMessage args)
    {
        var targetGrid = GetEntity(args.Grid);
        if (targetGrid == null)
            return;

        var xform = Transform(uid);
        if (xform.GridUid == null || !IsValidZMonitoringGrid(xform.GridUid.Value, targetGrid.Value))
            return;

        _selectedMonitorGrids[uid] = targetGrid.Value;
        component.FocusDevice = null;
        EnsureComp<NavMapComponent>(targetGrid.Value);
        component.AtmosDevices = GetAllAtmosDeviceNavMapData(targetGrid.Value);
        Dirty(uid, component);

        var (air, fire) = ReadAlarms(targetGrid.Value, true); // Pirate: multiz
        UpdateUIState(uid, air, fire, component, xform); // Pirate: multiz
    }

    private EntityUid GetSelectedMonitoringGrid(EntityUid consoleUid, TransformComponent xform)
    {
        if (xform.GridUid == null)
            return EntityUid.Invalid;

        if (_selectedMonitorGrids.TryGetValue(consoleUid, out var selectedGrid) &&
            IsValidZMonitoringGrid(xform.GridUid.Value, selectedGrid))
        {
            return selectedGrid;
        }

        _selectedMonitorGrids.Remove(consoleUid);
        return xform.GridUid.Value;
    }

    private bool IsValidZMonitoringGrid(EntityUid sourceGrid, EntityUid targetGrid)
    {
        if (sourceGrid == targetGrid)
            return true;

        return TryComp<CEZLinkedGridComponent>(sourceGrid, out var sourceLinked) &&
               TryComp<CEZLinkedGridComponent>(targetGrid, out var targetLinked) &&
               sourceLinked.ZNetwork.IsValid() &&
               sourceLinked.ZNetwork == targetLinked.ZNetwork;
    }
    #endregion

    private void OnFocusChangedMessage(EntityUid uid, AtmosAlertsComputerComponent component, AtmosAlertsComputerFocusChangeMessage args)
    {
        #region Pirate: multiz
        var focus = GetEntity(args.FocusDevice);
        if (focus != null)
        {
            var xform = Transform(uid);
            var selectedGrid = GetSelectedMonitoringGrid(uid, xform);

            if (selectedGrid == EntityUid.Invalid ||
                !TryComp(focus.Value, out TransformComponent? focusXform) ||
                focusXform.GridUid != selectedGrid)
            {
                component.FocusDevice = null;
                return;
            }
        }
        #endregion

        component.FocusDevice = args.FocusDevice;
    }

    private void OnGridSplit(ref GridSplitEvent args)
    {
        // Collect grids
        var allGrids = args.NewGrids.ToList();

        if (!allGrids.Contains(args.Grid))
            allGrids.Add(args.Grid);

        // Update atmos monitoring consoles that stand upon an updated grid
        var query = AllEntityQuery<AtmosAlertsComputerComponent, TransformComponent>();
        while (query.MoveNext(out var ent, out var entConsole, out var entXform))
        {
            if (entXform.GridUid == null)
                continue;

            if (!allGrids.Contains(GetSelectedMonitoringGrid(ent, entXform))) // Pirate: multiz
                continue;

            InitalizeConsole(ent, entConsole);
        }
    }

    private void OnDeviceAnchorChanged(EntityUid uid, AtmosAlertsDeviceComponent component, AnchorStateChangedEvent args)
    {
        OnDeviceAdditionOrRemoval(uid, component, args.Anchored);
    }

    private void OnDeviceTerminatingEvent(EntityUid uid, AtmosAlertsDeviceComponent component, ref EntityTerminatingEvent args)
    {
        OnDeviceAdditionOrRemoval(uid, component, false);
    }

    private void OnDeviceAdditionOrRemoval(EntityUid uid, AtmosAlertsDeviceComponent component, bool isAdding)
    {
        var xform = Transform(uid);
        var gridUid = xform.GridUid;

        if (gridUid == null)
            return;

        if (!TryComp<NavMapComponent>(xform.GridUid, out var navMap))
            return;

        if (!TryGetAtmosDeviceNavMapData(uid, component, xform, out var data))
            return;

        var netEntity = GetNetEntity(uid);

        var query = AllEntityQuery<AtmosAlertsComputerComponent, TransformComponent>();
        while (query.MoveNext(out var ent, out var entConsole, out var entXform))
        {
            if (gridUid != GetSelectedMonitoringGrid(ent, entXform)) // Pirate: multiz
                continue;

            if (isAdding)
            {
                entConsole.AtmosDevices.Add(data.Value);
            }

            else
            {
                entConsole.AtmosDevices.RemoveWhere(x => x.NetEntity == netEntity);
                _navMapSystem.RemoveNavMapRegion(gridUid.Value, navMap, netEntity);
            }

            Dirty(ent, entConsole);
        }
    }

    #endregion

    public static bool LegacyAlarms;
    public void OffsetSecond() => _updateTimer = 1.5f;
    public override void Update(float frameTime)
    {
        if (LegacyAlarms) {LegacyUpdate(frameTime);return;}
        base.Update(frameTime);

        _updateTimer += frameTime;

        if (_updateTimer >= UpdateTime)
        {
            _updateTimer -= UpdateTime;

            RefreshMonitors(); // Pirate: one pass per monitored grid, full entries only for open UIs.
        }
    }

    public void UpdateUIState
        (EntityUid uid,
        AtmosAlertsComputerEntry[] airAlarmStateData,
        AtmosAlertsComputerEntry[] fireAlarmStateData,
        AtmosAlertsComputerComponent component,
        TransformComponent xform)
    {
        if (!_userInterfaceSystem.IsUiOpen(uid, AtmosAlertsComputerUiKey.Key))
            return;

        var gridUid = GetSelectedMonitoringGrid(uid, xform); // Pirate: multiz

        if (!HasComp<MapGridComponent>(gridUid))
            return;

        // The grid must have a NavMapComponent to visualize the map in the UI
        EnsureComp<NavMapComponent>(gridUid);

        // Gathering remaining data to be send to the client
        var focusAlarmData = GetFocusAlarmData(uid, GetEntity(component.FocusDevice), gridUid);

        // Set the UI state
        _userInterfaceSystem.SetUiState(uid, AtmosAlertsComputerUiKey.Key,
            new AtmosAlertsComputerBoundInterfaceState(airAlarmStateData, fireAlarmStateData, focusAlarmData));
    }

    private AtmosAlertsFocusDeviceData? GetFocusAlarmData(EntityUid uid, EntityUid? focusDevice, EntityUid gridUid)
    {
        if (focusDevice == null || !TryComp(focusDevice.Value, out TransformComponent? focusDeviceXform)) // Goob - Fix (deleted focus device)
            return null;


        if (!focusDeviceXform.Anchored ||
            focusDeviceXform.GridUid != gridUid ||
            !TryComp<AirAlarmComponent>(focusDevice.Value, out var focusDeviceAirAlarm))
        {
            return null;
        }

        // Force update the sensors attached to the alarm
        if (!_userInterfaceSystem.IsUiOpen(focusDevice.Value, SharedAirAlarmInterfaceKey.Key))
        {
            _atmosDevNet.Register(focusDevice.Value, null);
            _atmosDevNet.Sync(focusDevice.Value, null);

            foreach ((var address, var _) in focusDeviceAirAlarm.SensorData)
                _atmosDevNet.Register(uid, null);
        }

        // Get the sensor data
        var temperatureData = (_airAlarmSystem.CalculateTemperatureAverage(focusDeviceAirAlarm), AtmosAlarmType.Normal);
        var pressureData = (_airAlarmSystem.CalculatePressureAverage(focusDeviceAirAlarm), AtmosAlarmType.Normal);
        var gasData = new Dictionary<Gas, (float, float, AtmosAlarmType)>();

        foreach ((var address, var sensorData) in focusDeviceAirAlarm.SensorData)
        {
            if (sensorData.TemperatureThreshold.CheckThreshold(sensorData.Temperature, out var temperatureState) &&
                (int) temperatureState > (int) temperatureData.Item2)
            {
                temperatureData = (temperatureData.Item1, temperatureState);
            }

            if (sensorData.PressureThreshold.CheckThreshold(sensorData.Pressure, out var pressureState) &&
                (int) pressureState > (int) pressureData.Item2)
            {
                pressureData = (pressureData.Item1, pressureState);
            }

            if (focusDeviceAirAlarm.SensorData.Sum(g => g.Value.TotalMoles) > 1e-8)
            {
                foreach ((var gas, var threshold) in sensorData.GasThresholds)
                {
                    if (!gasData.ContainsKey(gas))
                    {
                        float mol = _airAlarmSystem.CalculateGasMolarConcentrationAverage(focusDeviceAirAlarm, gas, out var percentage);

                        if (mol < 1e-8)
                            continue;

                        gasData[gas] = (mol, percentage, AtmosAlarmType.Normal);
                    }

                    if (threshold.CheckThreshold(gasData[gas].Item2, out var gasState) &&
                        (int) gasState > (int) gasData[gas].Item3)
                    {
                        gasData[gas] = (gasData[gas].Item1, gasData[gas].Item2, gasState);
                    }
                }
            }
        }

        return new AtmosAlertsFocusDeviceData(GetNetEntity(focusDevice.Value), temperatureData, pressureData, gasData);
    }

    private HashSet<AtmosAlertsDeviceNavMapData> GetAllAtmosDeviceNavMapData(EntityUid gridUid)
    {
        var atmosDeviceNavMapData = new HashSet<AtmosAlertsDeviceNavMapData>();

        var query = AllEntityQuery<AtmosAlertsDeviceComponent, TransformComponent>();
        while (query.MoveNext(out var ent, out var entComponent, out var entXform))
        {
            if (entXform.GridUid != gridUid)
                continue;

            if (TryGetAtmosDeviceNavMapData(ent, entComponent, entXform, out var data))
                atmosDeviceNavMapData.Add(data.Value);
        }

        return atmosDeviceNavMapData;
    }

    private bool TryGetAtmosDeviceNavMapData
        (EntityUid uid,
        AtmosAlertsDeviceComponent component,
        TransformComponent xform,
        [NotNullWhen(true)] out AtmosAlertsDeviceNavMapData? output)
    {
        output = null;

        if (!xform.Anchored)
            return false;

        output = new AtmosAlertsDeviceNavMapData(GetNetEntity(uid), GetNetCoordinates(xform.Coordinates), component.Group);

        return true;
    }

    private void InitalizeConsole(EntityUid uid, AtmosAlertsComputerComponent component)
    {
        var xform = Transform(uid);

        if (xform.GridUid == null)
            return;

        var grid = GetSelectedMonitoringGrid(uid, xform); // Pirate: multiz
        if (grid == EntityUid.Invalid) // Pirate: multiz
            return; // Pirate: multiz

        component.AtmosDevices = GetAllAtmosDeviceNavMapData(grid); // Pirate: multiz

        Dirty(uid, component);
    }
    public void LegacyUpdate(float frameTime)
    {
        base.Update(frameTime);

        _updateTimer += frameTime;

        if (_updateTimer >= UpdateTime)
        {
            _updateTimer -= UpdateTime;

            // Keep a list of UI entries for each gridUid, in case multiple consoles stand on the same grid
            var airAlarmEntriesForEachGrid = new Dictionary<EntityUid, AtmosAlertsComputerEntry[]>();
            var fireAlarmEntriesForEachGrid = new Dictionary<EntityUid, AtmosAlertsComputerEntry[]>();

            var query = AllEntityQuery<AtmosAlertsComputerComponent, TransformComponent>();
            while (query.MoveNext(out var ent, out var entConsole, out var entXform))
            {
                if (entXform?.GridUid == null)
                    continue;

                var gridUid = GetSelectedMonitoringGrid(ent, entXform); // Pirate: multiz
                if (gridUid == EntityUid.Invalid) // Pirate: multiz
                    continue; // Pirate: multiz

                // Make a list of alarm state data for all the air and fire alarms on the grid
                if (!airAlarmEntriesForEachGrid.TryGetValue(gridUid, out var airAlarmEntries)) // Pirate: multiz
                {
                    airAlarmEntries = GetAlarmStateData(gridUid, AtmosAlertsComputerGroup.AirAlarm).ToArray(); // Pirate: multiz
                    airAlarmEntriesForEachGrid[gridUid] = airAlarmEntries; // Pirate: multiz
                }

                if (!fireAlarmEntriesForEachGrid.TryGetValue(gridUid, out var fireAlarmEntries)) // Pirate: multiz
                {
                    fireAlarmEntries = GetAlarmStateData(gridUid, AtmosAlertsComputerGroup.FireAlarm).ToArray(); // Pirate: multiz
                    fireAlarmEntriesForEachGrid[gridUid] = fireAlarmEntries; // Pirate: multiz
                }

                // Determine the highest level of alert for the console (based on non-silenced alarms)
                var highestAlert = AtmosAlarmType.Invalid;

                foreach (var entry in airAlarmEntries)
                {
                    if (entry.AlarmState > highestAlert && !entConsole.SilencedDevices.Contains(entry.NetEntity))
                        highestAlert = entry.AlarmState;
                }

                foreach (var entry in fireAlarmEntries)
                {
                    if (entry.AlarmState > highestAlert && !entConsole.SilencedDevices.Contains(entry.NetEntity))
                        highestAlert = entry.AlarmState;
                }

                // Update the appearance of the console based on the highest recorded level of alert
                if (TryComp<AppearanceComponent>(ent, out var entAppearance))
                    _appearance.SetData(ent, AtmosAlertsComputerVisuals.ComputerLayerScreen, (int) highestAlert, entAppearance);

                // If the console UI is open, send UI data to each subscribed session
                UpdateUIState(ent, airAlarmEntries, fireAlarmEntries, entConsole, entXform);
            }
        }
    }
    private List<AtmosAlertsComputerEntry> GetAlarmStateData(EntityUid gridUid, AtmosAlertsComputerGroup group)
    {
        var alarmStateData = new List<AtmosAlertsComputerEntry>();

        var queryAlarms = AllEntityQuery<AtmosAlertsDeviceComponent, AtmosAlarmableComponent, DeviceNetworkComponent, TransformComponent>();
        while (queryAlarms.MoveNext(out var ent, out var entDevice, out var entAtmosAlarmable, out var entDeviceNetwork, out var entXform))
        {
            if (entXform.GridUid != gridUid)
                continue;

            if (!entXform.Anchored)
                continue;

            if (entDevice.Group != group)
                continue;

            if (!TryComp<MapGridComponent>(entXform.GridUid, out var mapGrid))
                continue;

            if (!TryComp<NavMapComponent>(entXform.GridUid, out var navMap))
                continue;

            // If emagged, change the alarm type to normal
            var alarmState = (entAtmosAlarmable.LastAlarmState == AtmosAlarmType.Emagged) ? AtmosAlarmType.Normal : entAtmosAlarmable.LastAlarmState;

            // Unpowered alarms can't sound
            if (TryComp<ApcPowerReceiverComponent>(ent, out var entAPCPower) && !entAPCPower.Powered)
                alarmState = AtmosAlarmType.Invalid;

            // Create entry
            var netEnt = GetNetEntity(ent);

            var entry = new AtmosAlertsComputerEntry
                (netEnt,
                GetNetCoordinates(entXform.Coordinates),
                entDevice.Group,
                alarmState,
                MetaData(ent).EntityName,
                entDeviceNetwork.Address);

            // Get the list of sensors attached to the alarm
            var sensorList = TryComp<DeviceListComponent>(ent, out var entDeviceList) ? _deviceListSystem.GetDeviceList(ent, entDeviceList) : null;

            if (sensorList?.Any() == true)
            {
                var alarmRegionSeeds = new HashSet<Vector2i>();

                // If valid and anchored, use the position of sensors as seeds for the region
                foreach (var (address, sensorEnt) in sensorList)
                {
                    if (!sensorEnt.IsValid() || !HasComp<AtmosMonitorComponent>(sensorEnt))
                        continue;

                    var sensorXform = Transform(sensorEnt);

                    if (sensorXform.Anchored && sensorXform.GridUid == entXform.GridUid)
                        alarmRegionSeeds.Add(_mapSystem.CoordinatesToTile(entXform.GridUid.Value, mapGrid, _transformSystem.GetMapCoordinates(sensorEnt, sensorXform)));
                }

                var regionProperties = new SharedNavMapSystem.NavMapRegionProperties(netEnt, AtmosAlertsComputerUiKey.Key, alarmRegionSeeds);
                _navMapSystem.AddOrUpdateNavMapRegion(gridUid, navMap, netEnt, regionProperties);
            }

            else
            {
                _navMapSystem.RemoveNavMapRegion(entXform.GridUid.Value, navMap, netEnt);
            }

            alarmStateData.Add(entry);
        }

        return alarmStateData;
    }
    public EntityUid[] BenchGrids()
    {
        var result=new HashSet<EntityUid>();
        var query = AllEntityQuery<AtmosAlertsComputerComponent, TransformComponent>();
        while(query.MoveNext(out var uid, out _, out var xform))
        {
            var grid = GetSelectedMonitoringGrid(uid, xform);
            if (grid != EntityUid.Invalid)
                result.Add(grid);
        }
        return result.ToArray();
    }

    public int ReadAll(EntityUid[] grids, bool legacy)
    {
        int count=0;
        foreach (var grid in grids)
        {
            var (air, fire) = legacy
                ? (GetAlarmStateData(grid, AtmosAlertsComputerGroup.AirAlarm).ToArray(), GetAlarmStateData(grid, AtmosAlertsComputerGroup.FireAlarm).ToArray())
                : ReadAlarms(grid, true);
            count += air.Length+fire.Length;
        }
        return count;
    }

    public void CheckParity(EntityUid[] grids)
    {
        foreach(var grid in grids)
        {
            var oldAir = GetAlarmStateData(grid, AtmosAlertsComputerGroup.AirAlarm).ToArray();
            var oldFire = GetAlarmStateData(grid, AtmosAlertsComputerGroup.FireAlarm).ToArray();
            var map=Comp<NavMapComponent>(grid);
            var regions=map.RegionProperties.ToDictionary(k=>k.Key,v=>new HashSet<Vector2i>(v.Value.Seeds));
            var (air,fire) = ReadAlarms(grid, true, _alarmLevels);
            if (!air.SequenceEqual(oldAir) || !fire.SequenceEqual(oldFire))
                throw new InvalidOperationException("changed open alarm entries");
            var (emptyAir,emptyFire)=ReadAlarms(grid,false,_alarmLevels);
            if(emptyAir.Length!=0 || emptyFire.Length!=0 || _alarmLevels.Count!=air.Length+fire.Length || !_alarmLevels.ToHashSet().SetEquals(air.Concat(fire).Select(e=>(e.NetEntity,e.AlarmState))))
                throw new InvalidOperationException("changed closed alarm states");
            if(regions.Count!=map.RegionProperties.Count || regions.Any(k=>!k.Value.SetEquals(map.RegionProperties[k.Key].Seeds)))
                throw new InvalidOperationException("changed seeds");
            Console.WriteLine($"PARITY air={air.Length} fire={fire.Length} regions={regions.Count} seeds={regions.Values.Sum(x=>x.Count)}");
        }
    }
}
