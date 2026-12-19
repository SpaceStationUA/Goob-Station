// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Shared.Lube;

[RegisterComponent]
public sealed partial class LubedComponent : Component
{
    [DataField("slipsLeft"), ViewVariables(VVAccess.ReadWrite)]
    public int SlipsLeft;

    [DataField("slipStrength"), ViewVariables(VVAccess.ReadWrite)]
    public int SlipStrength;

    [DataField] // Pirate: counterfeit cash disguises its coating.
    public bool ApplyNamePrefix = true;
}