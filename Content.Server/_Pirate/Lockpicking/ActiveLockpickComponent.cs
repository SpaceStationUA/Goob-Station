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

    [ViewVariables]
    public TimeSpan NextEffect;
}
