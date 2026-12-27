// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Server._Pirate.Lockpicking;

/// <summary>
/// Opt-in for storage locks. Airlocks use the permissions of their door electronics.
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
}

/// <summary>
/// Visible during close examination of a picked door or storage lock.
/// </summary>
[RegisterComponent]
public sealed partial class LockpickTracesComponent : Component;
