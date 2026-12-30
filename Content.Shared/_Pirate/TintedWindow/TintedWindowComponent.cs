// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.TintedWindow;

/// <summary>
/// Blocks the view from the side the pane faces. The other side can see through.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class TintedWindowComponent : Component
{
    [DataField, AutoNetworkedField]
    public Angle Arc = Angle.FromDegrees(120);

    /// <summary>Distance from the entity origin to the pane, along its normal.</summary>
    [DataField, AutoNetworkedField]
    public float Offset = 0.5f;
}
