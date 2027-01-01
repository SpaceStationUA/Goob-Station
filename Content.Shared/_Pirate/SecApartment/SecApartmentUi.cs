using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.SecApartment;

[Serializable, NetSerializable]
public enum SecApartmentUiKey : byte
{
    Key
}

[Serializable, NetSerializable]
public sealed class SecApartmentUpdateState(
    string stationName,
    List<CrewMemberInfo> unassignedSecurity,
    List<Squad> squads,
    PatrolSensorData sensors) : BoundUserInterfaceState
{
    public string StationName { get; } = stationName;
    public List<CrewMemberInfo> UnassignedSecurity { get; } = unassignedSecurity;
    public List<Squad> Squads { get; } = squads;
    public PatrolSensorData Sensors { get; } = sensors;
}

[Serializable, NetSerializable]
public readonly record struct PatrolVitals(bool IsAlive, bool IsCritical, float? DamagePercentage);

// Exact coordinates and historical readings belong to the monitoring server.
[Serializable, NetSerializable]
public sealed class PatrolSensorData
{
    public Dictionary<string, PatrolVitals> MemberStatuses { get; } = new();
    public Dictionary<string, (string Location, bool HasLocation)> SquadLocations { get; } = new();
}

[Serializable, NetSerializable]
public sealed class SensorStatusUpdateState(PatrolSensorData sensors) : BoundUserInterfaceMessage
{
    public PatrolSensorData Sensors { get; } = sensors;
}

[Serializable, NetSerializable]
public sealed class CreateSquadMessage(string squadName) : BoundUserInterfaceMessage
{
    public string SquadName { get; } = squadName;
}

[Serializable, NetSerializable]
public sealed class DeleteSquadMessage(string squadId) : BoundUserInterfaceMessage
{
    public string SquadId { get; } = squadId;

}

[Serializable, NetSerializable]
public sealed class RenameSquadMessage(string squadId, string newName) : BoundUserInterfaceMessage
{
    public string SquadId { get; } = squadId;
    public string NewName { get; } = newName;

}

[Serializable, NetSerializable]
public sealed class UpdateSquadDescriptionMessage(string squadId, string description)
    : BoundUserInterfaceMessage
{
    public string SquadId { get; } = squadId;
    public string Description { get; } = description;

}

[Serializable, NetSerializable]
public sealed class AddMemberToSquadMessage(string squadId, string memberId) : BoundUserInterfaceMessage
{
    public string SquadId { get; } = squadId;
    public string MemberId { get; } = memberId;

}

[Serializable, NetSerializable]
public sealed class RemoveMemberFromSquadMessage(string squadId, string memberId) : BoundUserInterfaceMessage
{
    public string SquadId { get; } = squadId;
    public string MemberId { get; } = memberId;

}

[Serializable, NetSerializable]
public sealed class ChangeSquadIconMessage(string squadId, SquadIconNum iconId) : BoundUserInterfaceMessage
{
    public string SquadId { get; } = squadId;
    public SquadIconNum IconId { get; } = iconId;

}

[Serializable, NetSerializable]
public sealed class ChangeSquadStatusMessage(string squadId, SquadStatus status) : BoundUserInterfaceMessage
{
    public string SquadId { get; } = squadId;
    public SquadStatus Status { get; } = status;
}

[Serializable, NetSerializable]
public sealed class TimerUpdateState(List<TimerEntry> timers) : BoundUserInterfaceMessage
{
    public List<TimerEntry> Timers { get; } = timers;

}

[Serializable, NetSerializable]
public sealed class RemoveTimerMessage(NetEntity timerUid) : BoundUserInterfaceMessage
{
    public NetEntity TimerUid { get; } = timerUid;
}
