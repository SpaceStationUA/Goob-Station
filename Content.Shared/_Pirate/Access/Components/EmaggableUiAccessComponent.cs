// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.Access.Components;

/// <summary>
/// Requires <see cref="Content.Shared.Access.Components.AccessReaderComponent"/> access to open the item's UI until it is emagged.
/// The emag itself has to be handled by another component, such as RestrictById.
/// </summary>
[RegisterComponent, NetworkedComponent, Access(typeof(Systems.EmaggableUiAccessSystem))]
public sealed partial class EmaggableUiAccessComponent : Component
{
    [DataField]
    public LocId PopupMessage = "lock-comp-has-user-access-fail";
}
