// SPDX-License-Identifier: MIT
// Ported from Moffstation c76ab7b2, see LICENSE-Moffstation.txt.

using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.Xenoarchaeology;

[RegisterComponent, NetworkedComponent, Access(typeof(XATDiceRollSystem)), AutoGenerateComponentState]
public sealed partial class XATDiceRollComponent : Component
{
    /// <summary>
    /// Required amount of sides for the trigger (null = don't care)
    /// </summary>
    [DataField, AutoNetworkedField]
    public int? RequiredSides;

    /// <summary>
    /// The dice must roll at least this for the trigger to work.
    /// </summary>
    [DataField, AutoNetworkedField]
    public int TriggerValue;

    /// <summary>
    /// Range within which the dice must be rolled for the trigger.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float Range = 15;
}
