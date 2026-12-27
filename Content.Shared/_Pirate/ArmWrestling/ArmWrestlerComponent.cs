// SPDX-License-Identifier: MIT
// Ported from ProjectOmu/OmuStation #2432 (Natch and fish).

using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.ArmWrestling;

[RegisterComponent, UnsavedComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ArmWrestlerComponent : Component
{
    [ViewVariables, AutoNetworkedField]
    public EntityUid Table;

    [ViewVariables, AutoNetworkedField]
    public int Side;

    [ViewVariables]
    public Angle RestRotation;
}
