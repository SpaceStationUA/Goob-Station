// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Server._Pirate.Lockpicking;

/// <summary>
/// A lock that can be picked. Locks without this component cannot be.
/// </summary>
[RegisterComponent]
public sealed partial class LockpickableComponent : Component
{
    /// <summary>
    /// The least advanced lockpick that opens this lock.
    /// </summary>
    [DataField(required: true)]
    public LockpickTier Tier;

    /// <summary>
    /// Overrides for particularly difficult locks.
    /// </summary>
    [DataField]
    public TimeSpan? TimeLimit;

    [DataField]
    public int? Rounds;

    [ViewVariables]
    public bool HasTraces;
}
