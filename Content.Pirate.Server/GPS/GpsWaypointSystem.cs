// SPDX-License-Identifier: AGPL-3.0-only

using System.Linq;
using Content.Goobstation.Shared.GPS;
using Content.Goobstation.Shared.GPS.Components;
using Content.Server._Pirate.Chat.Systems;
using Content.Shared._Pirate.GPS;
using Content.Shared.Emp;
using Content.Shared.Hands.EntitySystems;
using Robust.Shared.Map;

namespace Content.Pirate.Server.GPS;

[RegisterComponent]
public sealed partial class GpsWaypointsComponent : Component
{
    public readonly List<GpsWaypoint> Points = new(GpsWaypointState.MaxPoints);
    public int NextId;
}

/// <summary>Adventure Time GPS waypoints. Keep the coordinates on the device, separate from SOS tracking.</summary>
public sealed class GpsWaypointSystem : EntitySystem
{
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly PirateChatFilterSystem _filter = default!;

    public override void Initialize()
    {
        base.Initialize();
        Subs.BuiEvents<GPSComponent>(GpsUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnOpened);
            subs.Event<GpsAddWaypointMessage>(OnAdd);
            subs.Event<GpsRemoveWaypointMessage>(OnRemove);
        });
    }

    private void OnOpened(Entity<GPSComponent> ent, ref BoundUIOpenedEvent args)
    {
        if (TryComp<GpsWaypointsComponent>(ent.Owner, out var waypoints))
            UpdateState(ent.Owner, waypoints);
    }

    private bool CanEdit(EntityUid device, EntityUid user)
    {
        // Enabled controls public visibility on Pirate, not power.
        return _ui.IsUiOpen(device, GpsUiKey.Key, user) && _hands.IsHolding(user, device)
            && !HasComp<EmpDisabledComponent>(device);
    }

    private void OnAdd(Entity<GPSComponent> ent, ref GpsAddWaypointMessage args)
    {
        if (args.Name is not { Length: <= GpsWaypointState.MaxNameLength } ||
            args.Name.Any(char.IsControl) || !CanEdit(ent.Owner, args.Actor))
            return;

        var coordinates = _transform.GetMapCoordinates(ent.Owner);
        if (coordinates.MapId == MapId.Nullspace)
            return;

        var waypoints = EnsureComp<GpsWaypointsComponent>(ent.Owner);
        if (waypoints.Points.Count >= GpsWaypointState.MaxPoints || _filter.Reject(args.Actor, args.Name))
            return;

        var name = args.Name.Trim();
        if (name.Length == 0)
            name = Loc.GetString("pirate-gps-waypoint-default", ("number", waypoints.NextId + 1));

        waypoints.Points.Add(new GpsWaypoint(waypoints.NextId++, name, coordinates));
        UpdateState(ent.Owner, waypoints);
    }

    private void OnRemove(Entity<GPSComponent> ent, ref GpsRemoveWaypointMessage args)
    {
        if (!CanEdit(ent.Owner, args.Actor) || !TryComp<GpsWaypointsComponent>(ent.Owner, out var waypoints))
            return;

        // A delayed second click must never delete the next row.
        var id = args.Id;
        if (waypoints.Points.RemoveAll(point => point.Id == id) != 0)
            UpdateState(ent.Owner, waypoints);
    }

    private void UpdateState(EntityUid device, GpsWaypointsComponent waypoints)
    {
        _ui.SetUiState(device, GpsUiKey.Key, new GpsWaypointState(waypoints.Points.ToArray()));
    }
}
