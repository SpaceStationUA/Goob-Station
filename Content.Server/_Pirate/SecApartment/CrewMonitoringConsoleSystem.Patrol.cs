// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Pirate.ListeningPost.Components;
using Content.Shared._Pirate.SecApartment;
using Content.Shared.Medical.SuitSensor;

namespace Content.Server.Medical.CrewMonitoring;

public sealed partial class CrewMonitoringConsoleSystem
{
    // Pirate crew-monitoring servers only collect readings while subscribed. A patrol
    // tablet needs their live snapshots, but has no console UI for selecting a server.
    internal IEnumerable<SuitSensorStatus> GetPatrolSensors(Entity<SecApartmentComponent> tablet)
    {
        // A tablet moved to another station still manages its original station's roster.
        if (_station.GetOwningStation(tablet.Owner) != tablet.Comp.Station)
        {
            UnsubscribePatrolTablet(tablet);
            return Array.Empty<SuitSensorStatus>();
        }

        if (tablet.Comp.SensorServer is { } selected
            && TryComp<CrewMonitoringServerComponent>(selected, out var current)
            && IsServerInRange(tablet.Owner, selected)
            && IsServerResponding(selected))
        {
            _crewServers.AddSubscriber(current, tablet.Owner);
            return current.SensorStatus.Values;
        }

        UnsubscribePatrolTablet(tablet);
        var servers = EntityQueryEnumerator<CrewMonitoringServerComponent>();
        while (servers.MoveNext(out var uid, out var server))
        {
            if (HasComp<LongRangeCrewMonitoringServerComponent>(uid)
                || !IsServerInRange(tablet.Owner, uid)
                || !IsServerResponding(uid))
                continue;

            tablet.Comp.SensorServer = uid;
            _crewServers.AddSubscriber(server, tablet.Owner);
            return server.SensorStatus.Values;
        }

        return Array.Empty<SuitSensorStatus>();
    }

    internal void UnsubscribePatrolTablet(Entity<SecApartmentComponent> tablet)
    {
        if (TryComp<CrewMonitoringServerComponent>(tablet.Comp.SensorServer, out var server))
            _crewServers.RemoveSubscriber(server, tablet.Owner);
        tablet.Comp.SensorServer = null;
    }
}
