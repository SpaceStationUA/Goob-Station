// SPDX-FileCopyrightText: 2026 Pirate
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Utility;

namespace Content.Client._Pirate.Chat;

/// <summary>
/// A click-through caption in the viewport. Only its copy in the settings editor accepts input.
/// </summary>
public sealed class ChatHudPanel : Control
{
    public const int MinFontSize = 10;
    public const int MaxFontSize = 22;

    private readonly PanelContainer _panel;
    private readonly RichTextLabel _label;
    private Vector2 _anchor;
    private bool _dragging;
    public event Action<Vector2>? Moved;

    public ChatHudPanel()
    {
        _panel = new PanelContainer
        {
            PanelOverride = new StyleBoxFlat(Color.FromHex("#101420D9")),
            RectClipContent = true,
            MouseFilter = MouseFilterMode.Ignore,
        };
        _label = new RichTextLabel
        {
            Margin = new Thickness(8, 4),
            MouseFilter = MouseFilterMode.Ignore,
        };
        _panel.AddChild(_label);
        AddChild(_panel);
    }

    public void SetAnchor(Vector2 anchor)
    {
        _anchor = Vector2.Clamp(anchor, Vector2.Zero, Vector2.One);
        InvalidateArrange();
    }

    public void ShowDraft(FormattedMessage message)
    {
        _label.SetMessage(message);
        Visible = true;
    }

    public void ShowAnnouncement(string text, int size, Color color)
    {
        size = Math.Clamp(size, MinFontSize, MaxFontSize);
        var formatted = FormattedMessage.FromMarkupOrThrow($"[font size={size}]{FormattedMessage.EscapeText(text)}[/font]");
        _label.SetMessage(formatted, tagsAllowed: null, defaultColor: color.WithAlpha(1f));
        Visible = true;
    }

    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        _panel.Measure(new Vector2(Math.Min(540, availableSize.X * 0.65f), availableSize.Y));
        return Vector2.Zero;
    }

    protected override Vector2 ArrangeOverride(Vector2 finalSize)
    {
        var size = Vector2.Min(finalSize, _panel.DesiredSize);
        _panel.Arrange(UIBox2.FromDimensions((finalSize - size) * _anchor, size));
        return finalSize;
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);
        if (Moved == null || args.Function != EngineKeyFunctions.UIClick)
            return;

        _dragging = true;
        MoveTo(args.RelativePosition);
        args.Handle();
    }

    protected override void KeyBindUp(GUIBoundKeyEventArgs args)
    {
        base.KeyBindUp(args);
        if (args.Function == EngineKeyFunctions.UIClick)
            _dragging = false;
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args)
    {
        base.MouseMove(args);
        if (_dragging)
            MoveTo(args.RelativePosition);
    }

    private void MoveTo(Vector2 position)
    {
        var remaining = Vector2.Max(Size - _panel.Size, Vector2.One);
        var anchor = (position - _panel.Size / 2) / remaining;
        Moved?.Invoke(Vector2.Clamp(anchor, Vector2.Zero, Vector2.One));
    }
}
