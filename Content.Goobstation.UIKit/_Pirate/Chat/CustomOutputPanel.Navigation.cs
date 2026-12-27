// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Robust.Shared.Timing;

namespace Content.Goobstation.UIKit.UserInterface.Controls;

public sealed partial class CustomOutputPanel
{
    [Dependency] private IGameTiming _timing = default!;
    private int _highlightedEntry = -1;
    private TimeSpan _highlightUntil;

    public int? EntryAtPixel(Vector2 position, bool textOnly = false)
    {
        var box = _getContentBox();
        if (!box.Contains(position))
            return null;

        var y = position.Y - box.Top + _scrollBar.Value;
        var separation = _getFont().GetLineSeparation(UIScale);
        var index = 0;
        foreach (ref var entry in _entries)
        {
            if (y >= 0 && y < entry.Height)
                return !textOnly || position.X - box.Left < entry.Width ? index : null;
            y -= entry.Height + separation;
            index++;
        }

        return null;
    }

    public void ScrollToEntry(int index)
    {
        if (index < 0 || index >= EntryCount)
            return;

        var separation = _getFont().GetLineSeparation(UIScale);
        var top = 0;
        for (var i = 0; i < index; i++)
            top += _entries[i].Height + separation;

        // Leave a little context above the match and most of the page for replies.
        _scrollBar.Value = top - _scrollBar.Page * 0.2f;
        _isAtBottom = _scrollBar.IsAtEnd;
        _highlightedEntry = index;
        _highlightUntil = _timing.RealTime + TimeSpan.FromSeconds(2);
    }
}
