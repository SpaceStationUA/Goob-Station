// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.Lockpicking;

/// <summary>
/// The current row is only visible to the player holding the pick.
/// </summary>
[RegisterComponent, UnsavedComponent, NetworkedComponent, AutoGenerateComponentState]
[AutoGenerateComponentPause]
public sealed partial class LockpickingComponent : Component
{
    public override bool SendOnlyToOwner => true;

    public const int Attempts = 3;

    [ViewVariables]
    public ushort DoAfterIndex;

    [ViewVariables, AutoPausedField, AutoNetworkedField]
    public TimeSpan Deadline;

    [ViewVariables, AutoNetworkedField]
    public Direction[] Sequence = [];

    [ViewVariables, AutoNetworkedField]
    public int Round = 1;

    [ViewVariables, AutoNetworkedField]
    public int Rounds;

    [ViewVariables, AutoNetworkedField]
    public int Progress;

    [ViewVariables, AutoNetworkedField]
    public int Fumbles;

    public bool Solved => Round == Rounds && Progress == Sequence.Length;
}
