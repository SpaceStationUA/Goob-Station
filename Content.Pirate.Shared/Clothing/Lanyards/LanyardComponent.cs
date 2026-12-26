// SPDX-License-Identifier: AGPL-3.0-only
// Adapted from Delta-V #6580.

using Robust.Shared.GameStates;

namespace Content.Pirate.Shared.Clothing.Lanyards;

/// <summary>
/// Displays the inserted paper in a separate examine tab while worn.
/// </summary>
[RegisterComponent, NetworkedComponent]
[Access(typeof(LanyardSystem))]
public sealed partial class LanyardComponent : Component
{
    [DataField]
    public string SlotName = "lanyard_label";
}
