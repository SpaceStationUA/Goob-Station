// SPDX-License-Identifier: MIT
// Adapted from Starlight (see LICENSE-Starlight.txt).

using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._Pirate.Cargo.MailCompanion;

[RegisterComponent]
public sealed partial class MailCompanionComponent : Component
{
    [DataField]
    public TimeSpan TrackingDuration = TimeSpan.FromMinutes(1);

    [DataField]
    public TimeSpan CooldownDuration = TimeSpan.FromSeconds(30);

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer))]
    public TimeSpan? ExpiresAt;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer))]
    public TimeSpan? CooldownEndsAt;

    public EntityUid? TrackedDelivery;

    public EntityUid? TrackedTarget;

    public EntityUid? TrackedSensor;

    public EntityUid? LastUser;

    public string? RecipientName;

    public MailCompanionStatus Status = MailCompanionStatus.Idle;

    public TimeSpan NextUpdate;
}
