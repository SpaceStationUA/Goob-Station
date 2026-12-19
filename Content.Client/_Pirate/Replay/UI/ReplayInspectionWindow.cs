// SPDX-FileCopyrightText: 2026 Starlight contributors
// SPDX-License-Identifier: MIT

using System.Numerics;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Utility;

namespace Content.Client._Pirate.Replay.UI;

/// <summary>
/// Read-only health or solution report, refreshed by <see cref="ReplayObserverSystem"/> as the replay plays.
/// </summary>
public sealed class ReplayInspectionWindow : DefaultWindow
{
    private readonly RichTextLabel _label = new() { VerticalAlignment = VAlignment.Top };
    private string? _markup;

    public ReplayInspectionWindow()
    {
        MinSize = new Vector2(280, 120);
        SetSize = new Vector2(320, 260);
        Contents.AddChild(new ScrollContainer
        {
            HScrollEnabled = false,
            VerticalExpand = true,
            Children = { _label },
        });
    }

    public void SetContents(FormattedMessage msg)
    {
        // Skip relayout when nothing changed, which is most frames.
        var markup = msg.ToMarkup();
        if (markup == _markup)
            return;

        _markup = markup;
        _label.SetMessage(msg);
    }
}
