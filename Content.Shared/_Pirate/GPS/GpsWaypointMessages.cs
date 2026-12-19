// SPDX-FileCopyrightText: Adventure Time SS14 contributors
// SPDX-License-Identifier: AGPL-3.0-only

using Robust.Shared.Map;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.GPS;

[Serializable, NetSerializable]
public readonly record struct GpsWaypoint(int Id, string Name, MapCoordinates Coordinates);

[Serializable, NetSerializable]
public sealed class GpsRequestWaypointsMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class GpsWaypointsMessage(GpsWaypoint[] points) : BoundUserInterfaceMessage
{
    public const int MaxPoints = 3;
    public const int MaxNameLength = 12;
    public readonly GpsWaypoint[] Points = points;
}

[Serializable, NetSerializable]
public sealed class GpsAddWaypointMessage(string name) : BoundUserInterfaceMessage
{
    public readonly string Name = name;
}

[Serializable, NetSerializable]
public sealed class GpsRemoveWaypointMessage(int id) : BoundUserInterfaceMessage
{
    public readonly int Id = id;
}
