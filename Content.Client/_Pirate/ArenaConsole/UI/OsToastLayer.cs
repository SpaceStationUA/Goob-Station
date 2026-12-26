// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate port of AdventureTimeSS14/space_station_ADT, Inconnu Arena (8393b608).

using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Timing;

namespace Content.Client._Pirate.ArenaConsole.UI;

public sealed class OsToastLayer : Control
{
    private const float ToastWidth = 280f;
    private const float ToastHeight = 36f;

    private readonly List<OsToast> _finished = new();

    public OsToastLayer()
    {
        MouseFilter = MouseFilterMode.Ignore;
    }

    public void Add(string text, Color accent, bool animate)
    {
        AddChild(new OsToast(text, accent, animate));
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        _finished.Clear();

        foreach (var child in Children)
        {
            if (child is OsToast { Finished: true } toast)
                _finished.Add(toast);
        }

        foreach (var toast in _finished)
        {
            RemoveChild(toast);
            toast.Dispose();
        }
    }

    protected override Vector2 ArrangeOverride(Vector2 finalSize)
    {
        var bottom = finalSize.Y - 10f;

        for (var i = ChildCount - 1; i >= 0; i--)
        {
            if (GetChild(i) is not OsToast toast)
                continue;

            var height = MathF.Max(ToastHeight, toast.DesiredSize.Y);
            var slide = (1f - toast.Appear) * 24f;

            var top = bottom - height;

            toast.Arrange(new UIBox2(
                finalSize.X - ToastWidth - 10f + slide,
                top,
                finalSize.X - 10f + slide,
                bottom));

            bottom -= height + 6f;
        }

        return finalSize;
    }
}

public sealed class OsToast : Control
{
    private readonly Color _accent;
    private readonly bool _animate;

    public float Appear;

    private float _life = 4f;

    public bool Finished { get; private set; }

    public OsToast(string text, Color accent, bool animate)
    {
        _accent = accent;
        _animate = animate;

        MouseFilter = MouseFilterMode.Ignore;

        AddChild(new Label
        {
            Text = text,
            Modulate = OsStyle.Text,
            ClipText = true,
            VerticalAlignment = VAlignment.Center,
            Margin = new Thickness(12f, 0f, 8f, 0f),
        });

        if (!animate)
            Appear = 1f;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        _life -= args.DeltaSeconds;

        var target = _life > 0f ? 1f : 0f;

        Appear = _animate
            ? MathHelper.Lerp(Appear, target, 1f - MathF.Exp(-args.DeltaSeconds * 14f))
            : target;
        Modulate = Color.White.WithAlpha(Math.Clamp(Appear, 0f, 1f));

        Parent?.InvalidateArrange();

        if (_life > 0f || Appear > 0.02f)
            return;

        Finished = true;
        Visible = false;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        var scale = UIScale;
        var box = new UIBox2(0f, 0f, PixelWidth, PixelHeight);

        OsDraw.Shadow(handle, box, 5f * scale, 8f * scale, 0.4f * Modulate.A);
        OsDraw.Framed(handle, box, 5f * scale, scale, OsStyle.WindowBorder, OsStyle.Panel);

        handle.DrawRect(new UIBox2(scale, 6f * scale, 4f * scale, PixelHeight - 6f * scale), _accent);

        base.Draw(handle);
    }
}
