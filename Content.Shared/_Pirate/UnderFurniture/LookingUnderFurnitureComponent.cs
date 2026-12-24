// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.UnderFurniture;

/// <summary>
/// The mob is looking under furniture, so whatever it places on furniture goes under it instead.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class LookingUnderFurnitureComponent : Component;
