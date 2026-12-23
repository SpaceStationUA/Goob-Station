// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;

namespace Content.Goobstation.Shared.HisGrace;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class HisGraceUserComponent : Component
{
    // Pirate: only the holder needs the multiplier to predict movement.
    public override bool SendOnlyToOwner => true;

    /// <summary>
    ///  The current speed modifier of His Grace.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float SpeedMultiplier = 1.2f;

    /// <summary>
    /// The initial speed modifier of His Grace.
    /// </summary>
    [DataField]
    public float BaseSpeedMultiplier = 1.2f;

    /// <summary>
    /// The UID of the His Grace this entity is linked to.
    /// </summary>
    [DataField]
    public EntityUid? HisGrace;

    /// <summary>
    /// The stam crit threshold the user gains when holding.
    /// </summary>
    [DataField]
    public float HoldingStamCritThreshold = 1000f;

    [ViewVariables]
    public float BaseStamCritThreshold;
}
