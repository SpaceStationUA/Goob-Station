// SPDX-License-Identifier: AGPL-3.0-or-later
// Trauma Station 855662c6

using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.Chemistry;

/// <summary>Supplies the injector from a removable vial, with no internal reservoir.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class VialHyposprayComponent : Component
{
    [DataField]
    public string Slot = "vial";
}
