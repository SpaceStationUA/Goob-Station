// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Pirate.Server.Changeling;

[RegisterComponent]
public sealed partial class ChangelingImplantComponent : Component
{
    [DataField]
    public bool GrantedAbilities;
}
