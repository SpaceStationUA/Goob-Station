// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Shared._Pirate.UnderFurniture;

/// <summary>
/// Remembers what was put under this furniture, so the items are released when it goes away.
/// </summary>
[RegisterComponent]
public sealed partial class CoveringFurnitureComponent : Component
{
    [DataField]
    public HashSet<EntityUid> Items = new();
}
