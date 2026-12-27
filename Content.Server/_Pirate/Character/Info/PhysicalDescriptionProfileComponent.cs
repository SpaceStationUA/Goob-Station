// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Server._Pirate.Character.Info;

/// <summary>The character slot that supplied this mind's original physical description.</summary>
[RegisterComponent]
public sealed partial class PhysicalDescriptionProfileComponent : Component
{
    public int Slot;
}
