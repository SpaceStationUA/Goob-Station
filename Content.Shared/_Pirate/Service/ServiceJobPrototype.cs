// SPDX-License-Identifier: AGPL-3.0-only
// Ported from Impstation #3377.

using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared._Pirate.Service;

/// <summary>
///     Prototype for a service job.
///     This job contains a description of a station event, which
///     the service department can choose to initiate.
/// </summary>
[Prototype]
public sealed partial class ServiceJobPrototype : IPrototype
{
    /// <inheritdoc/>
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    ///     Name of the event.
    /// </summary>
    [DataField(required: true)]
    public LocId Name = string.Empty;

    /// <summary>
    ///     Description of the event.
    /// </summary>
    [DataField]
    public LocId Description = string.Empty;

    /// <summary>
    ///     Timer from when the event is selected to when the event is announced over station communications.
    /// </summary>
    [DataField]
    public TimeSpan Timer = TimeSpan.FromMinutes(45);

    /// <summary>
    ///     Announcement to be sent over station-wide communications when the timer expires.
    /// </summary>
    [DataField(required: true)]
    public LocId StartAnnounce = string.Empty;

    /// <summary>
    ///     Optional sprite representing this job.
    /// </summary>
    [DataField]
    public SpriteSpecifier? Sprite;
}
