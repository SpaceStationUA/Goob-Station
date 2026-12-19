// SPDX-License-Identifier: AGPL-3.0-only
// Ported from Impstation #3377.

using Content.Shared.Radio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Service;

/// <summary>
///     Used to view the service job board ui
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class ServiceJobBoardConsoleComponent : Component
{
    /// <summary>
    ///     Radio channel that job selected messages are announced on.
    /// </summary>
    [DataField]
    public ProtoId<RadioChannelPrototype> AnnounceChannel = "Service";
}

[Serializable, NetSerializable]
public sealed class ServiceJobBoardConsoleState : BoundUserInterfaceState
{
    public List<ProtoId<ServiceJobPrototype>> AvailableJobs;
    public ProtoId<ServiceJobPrototype>? ActiveJob;
    public TimeSpan? EndTime;
    public int Revision;

    public ServiceJobBoardConsoleState(List<ProtoId<ServiceJobPrototype>> availableJobs,
    ProtoId<ServiceJobPrototype>? activeJob,
    TimeSpan? endTime, int revision)
    {
        AvailableJobs = availableJobs;
        ActiveJob = activeJob;
        EndTime = endTime;
        Revision = revision;
    }
}

[Serializable, NetSerializable]
public sealed class ServiceJobBoardSelectMessage : BoundUserInterfaceMessage
{
    public int Revision;
    public string JobId;

    public ServiceJobBoardSelectMessage(string jobId, int revision)
    {
        JobId = jobId;
        Revision = revision;
    }
}

[Serializable, NetSerializable]
public enum ServiceJobBoardUiKey : byte
{
    Key
}
