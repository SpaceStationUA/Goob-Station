// SPDX-FileCopyrightText: 2026 Pirate
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._Pirate.Chat;

/// <summary>Keep both halves of the separated HUD in logical UI units at every scale.</summary>
public sealed class ChatSplitContainer : SplitContainer
{
    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        // Robust measures the children correctly but adds the second child's physical pixel size.
        base.MeasureOverride(availableSize);
        if (Splits is not { } children)
            return Vector2.Zero;

        var first = children.First.DesiredSize;
        var second = children.Second.DesiredSize;
        return Orientation == SplitOrientation.Vertical
            ? new Vector2(Math.Max(first.X, second.X), first.Y + SplitWidth + second.Y)
            : new Vector2(first.X + SplitWidth + second.X, Math.Max(first.Y, second.Y));
    }
}
