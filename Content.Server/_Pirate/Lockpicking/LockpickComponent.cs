// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Server._Pirate.Lockpicking;

/// <summary>
/// How advanced a lockpick is, or has to be to open a lock.
/// </summary>
public enum LockpickTier : byte
{
    /// <summary>
    /// For locks: cannot be picked at all.
    /// </summary>
    None,
    Basic,
    Electronic,
}

/// <summary>
/// An item that can pick storage locks and access-controlled doors.
/// </summary>
[RegisterComponent]
public sealed partial class LockpickComponent : Component
{
    [DataField(required: true)]
    public LockpickTier Tier;

    [DataField(required: true)]
    public TimeSpan TimeLimit;

    /// <summary>
    /// Whether a finished attempt can be noticed by examining the lock.
    /// </summary>
    [DataField]
    public bool LeavesTraces;

    /// <summary>
    /// Repeated for as long as the lock is being picked.
    /// </summary>
    [DataField]
    public SoundSpecifier? Sound;

    [DataField]
    public TimeSpan EffectInterval = TimeSpan.FromSeconds(2);

    [DataField]
    public EntProtoId? Effect;

    [DataField]
    public SoundSpecifier? BreakSound;
}
