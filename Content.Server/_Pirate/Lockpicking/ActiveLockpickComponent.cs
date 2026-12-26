// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.DoAfter;

namespace Content.Server._Pirate.Lockpicking;

/// <summary>
/// A lockpick that is being used right now.
/// </summary>
[RegisterComponent]
public sealed partial class ActiveLockpickComponent : Component
{
    [ViewVariables]
    public DoAfterId DoAfter;

    [ViewVariables]
    public EntityUid Target;

    public LockpickChallenge Challenge;

    [ViewVariables]
    public TimeSpan NextEffect;
}

/// <summary>
/// Rechecked on completion so a replacement access board cannot turn an easy lock into a harder one mid-game.
/// </summary>
public readonly record struct LockpickChallenge(LockpickTier Tier, int Rounds, int Length, TimeSpan TimeLimit, bool Door = false);
