// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Server._Pirate.Objectives.Components;

[RegisterComponent]
public sealed partial class PsionicEscapeConditionComponent : Component
{
    [DataField]
    public int Target = 300;
}
