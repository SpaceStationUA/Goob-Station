// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Atmos.Monitor.Components;
using Content.Server.Power.Components;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.Consoles;
using Content.Shared.Atmos.Monitor;
using Content.Shared.DeviceNetwork.Components;
using Content.Shared.Pinpointer;
using Robust.Shared.Map.Components;

namespace Content.Server.Atmos.Monitor.Systems;

public sealed partial class AtmosAlertsComputerSystem
{
    private static readonly Enum MonitorKey = AtmosAlertsComputerUiKey.Key;
    private readonly HashSet<Vector2i> _alarmSeeds = new();
    private readonly List<(NetEntity Device, AtmosAlarmType State)> _alarmLevels = new();

    // Consoles on the same deck share sensor data, but may have different silenced devices.
    private void RefreshMonitors()
    {
        var byGrid = new Dictionary<EntityUid, List<Entity<AtmosAlertsComputerComponent, TransformComponent>>>();
        var query = AllEntityQuery<AtmosAlertsComputerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var console, out var xform))
        {
            var grid = GetSelectedMonitoringGrid(uid, xform);
            if (grid == EntityUid.Invalid)
                continue;

            if (!byGrid.TryGetValue(grid, out var consoles))
                byGrid.Add(grid, consoles = new());

            consoles.Add((uid, console, xform));
        }

        foreach (var (grid, consoles) in byGrid)
        {
            var showDetails = false;
            foreach (var console in consoles)
            {
                if (!_userInterfaceSystem.IsUiOpen(console.Owner, MonitorKey))
                    continue;

                showDetails = true;
                break;
            }

            var (air, fire) = ReadAlarms(grid, showDetails, _alarmLevels);
            foreach (var (uid, console, xform) in consoles)
            {
                var highest = AtmosAlarmType.Invalid;
                foreach (var (device, state) in _alarmLevels)
                {
                    if (state > highest && !console.SilencedDevices.Contains(device))
                        highest = state;
                }

                if (TryComp<AppearanceComponent>(uid, out var appearance))
                    _appearance.SetData(uid, AtmosAlertsComputerVisuals.ComputerLayerScreen, (int) highest, appearance);

                if (showDetails)
                    UpdateUIState(uid, air, fire, console, xform);
            }
        }
    }

    // Even with every UI closed, the console lights and the nav map still need to be updated.
    private (AtmosAlertsComputerEntry[] Air, AtmosAlertsComputerEntry[] Fire) ReadAlarms(
        EntityUid grid,
        bool showDetails,
        List<(NetEntity Device, AtmosAlarmType State)>? levels = null)
    {
        levels?.Clear();
        if (!TryComp<MapGridComponent>(grid, out var mapGrid) || !TryComp<NavMapComponent>(grid, out var navMap))
            return ([], []);

        List<AtmosAlertsComputerEntry>? air = showDetails ? new() : null;
        List<AtmosAlertsComputerEntry>? fire = showDetails ? new() : null;
        var query = AllEntityQuery<AtmosAlertsDeviceComponent, AtmosAlarmableComponent, DeviceNetworkComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var device, out var alarm, out var network, out var xform))
        {
            if (xform.GridUid != grid || !xform.Anchored ||
                device.Group is not (AtmosAlertsComputerGroup.AirAlarm or AtmosAlertsComputerGroup.FireAlarm))
                continue;

            var state = alarm.LastAlarmState == AtmosAlarmType.Emagged ? AtmosAlarmType.Normal : alarm.LastAlarmState;
            if (TryComp<ApcPowerReceiverComponent>(uid, out var receiver) && !receiver.Powered)
                state = AtmosAlarmType.Invalid;

            var net = GetNetEntity(uid);
            levels?.Add((net, state));
            UpdateAlarmRegion(uid, net, grid, mapGrid, navMap);

            var entries = device.Group == AtmosAlertsComputerGroup.AirAlarm ? air : fire;
            entries?.Add(new AtmosAlertsComputerEntry(net, GetNetCoordinates(xform.Coordinates),
                device.Group, state, MetaData(uid).EntityName, network.Address));
        }

        return (air?.ToArray() ?? [], fire?.ToArray() ?? []);
    }

    private void UpdateAlarmRegion(EntityUid uid, NetEntity net, EntityUid grid, MapGridComponent mapGrid, NavMapComponent navMap)
    {
        var hasDevices = false;
        _alarmSeeds.Clear();
        if (TryComp<DeviceListComponent>(uid, out var list))
        {
            // GetDeviceList also filters out devices without a network. Addresses aren't needed here.
            foreach (var sensor in _deviceListSystem.GetAllDevices(uid, list))
            {
                if (!HasComp<DeviceNetworkComponent>(sensor))
                    continue;

                hasDevices = true;
                if (!sensor.IsValid() || !HasComp<AtmosMonitorComponent>(sensor))
                    continue;

                var xform = Transform(sensor);
                if (xform.Anchored && xform.GridUid == grid)
                    _alarmSeeds.Add(_mapSystem.CoordinatesToTile(grid, mapGrid, _transformSystem.GetMapCoordinates(sensor, xform)));
            }
        }

        if (!hasDevices)
        {
            _navMapSystem.RemoveNavMapRegion(grid, navMap, net);
            return;
        }

        // Never hand the mutable scratch set to the nav map, which retains the seeds across ticks.
        var seeds = navMap.RegionProperties.TryGetValue(net, out var previous) && previous.Seeds.SetEquals(_alarmSeeds)
            ? previous.Seeds
            : new HashSet<Vector2i>(_alarmSeeds);
        var properties = new SharedNavMapSystem.NavMapRegionProperties(net, MonitorKey, seeds);
        _navMapSystem.AddOrUpdateNavMapRegion(grid, navMap, net, properties);
    }
}
