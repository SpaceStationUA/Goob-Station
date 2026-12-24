// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.UnderFurniture;

/// <summary>
/// An item that was put under a table or counter and is drawn beneath it.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class UnderFurnitureComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid? Furniture;
}
