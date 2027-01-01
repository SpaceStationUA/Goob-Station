// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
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

public static class TintedWindowVisibility
{
    public static bool BlocksView(TintedWindowComponent window, Vector2 position, Angle rotation, Vector2 viewer)
    {
        var pane = position + rotation.ToWorldVec() * window.Offset;
        var direction = Angle.FromWorldVec(viewer - pane);
        return Math.Abs(Angle.ShortestDistance(rotation, direction).Theta) < window.Arc.Theta / 2;
    }
}
