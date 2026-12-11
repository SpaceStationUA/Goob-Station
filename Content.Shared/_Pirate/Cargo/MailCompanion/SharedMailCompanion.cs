// SPDX-License-Identifier: MIT
// Adapted from Starlight (see LICENSE-Starlight.txt).

using Robust.Shared.Map;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Cargo.MailCompanion;

[Serializable, NetSerializable]
public enum MailCompanionUiKey : byte
{
    Key
}

[Serializable, NetSerializable]
public enum MailCompanionStatus : byte
{
    Idle,
    Tracking,
    Cooldown,
    SensorsOff,
    TrackingUnavailable,
    RecipientUnavailable,
    DeliveryOpened,
    DeliveryAlreadyOpened,
    Expired
}

[Serializable, NetSerializable]
public enum MailCompanionVisuals : byte
{
    State
}

[Serializable, NetSerializable]
public enum MailCompanionVisualLayers : byte
{
    Base
}

[Serializable, NetSerializable]
public enum MailCompanionVisualState : byte
{
    Idle,
    Active
}

[Serializable, NetSerializable]
public sealed partial class MailCompanionState : BoundUserInterfaceState
{
    public string? RecipientName;
    public MailCompanionStatus Status;
    public TimeSpan TimeRemaining;
    public MailRecipient? TrackedSensor;

    public MailCompanionState(string? recipientName, MailCompanionStatus status, TimeSpan timeRemaining, MailRecipient? trackedSensor)
    {
        RecipientName = recipientName;
        Status = status;
        TimeRemaining = timeRemaining;
        TrackedSensor = trackedSensor;
    }
}

// Pirate: send a single public location and job, never the crew's medical data.
[Serializable, NetSerializable]
public sealed record MailRecipient(NetEntity SuitSensorUid, string Name, string Job, string JobIcon, NetCoordinates Coordinates);
