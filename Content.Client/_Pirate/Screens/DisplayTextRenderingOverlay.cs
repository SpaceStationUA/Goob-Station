// SPDX-License-Identifier: AGPL-3.0-only

using System.Linq;
using System.Numerics;
using System.Threading;
using JetBrains.Annotations;
using Robust.Client.Animations;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;

namespace Content.Client._Pirate.Screens;

[UsedImplicitly]
public sealed class DisplayTextRenderingOverlay : Overlay
{
    [Dependency] private readonly IClyde _clyde = default!;
    private readonly SpriteSystem _sprite;
    private readonly AnimationPlayerSystem _animationPlayer;

    public override OverlaySpace Space => OverlaySpace.ScreenSpaceBelowWorld;

    private readonly Queue<(Entity<DisplayTextVisualsComponent> Entity, Font Font, CancellationToken Cancellation)> _queue = new();

    public const string MarqueeKey = "pirate-display-text-screen-marquee";

    public DisplayTextRenderingOverlay(SpriteSystem sprite, AnimationPlayerSystem animationPlayer)
    {
        IoCManager.InjectDependencies(this);
        _sprite = sprite;
        _animationPlayer = animationPlayer;

        ZIndex = -100; // this needs to render before almost everything
    }

    public CancellationTokenSource QueueRender(
        Entity<DisplayTextVisualsComponent> ent,
        Font font)
    {
        var source = new CancellationTokenSource();
        _queue.Enqueue((ent, font, source.Token));

        return source;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var screenHandle = args.ScreenHandle;

        while (_queue.TryDequeue(out var queued))
        {
            if (queued.Cancellation.IsCancellationRequested)
                continue;

            var font = queued.Font;
            foreach (var row in queued.Entity.Comp.Rows)
            {
                if (row.Text == string.Empty)
                {
                    _sprite.LayerSetTexture(queued.Entity.Owner, row.Layer, (Texture?) null);
                    row.Texture?.Dispose();
                    row.Texture = null;
                    continue;
                }

                var dimensions = screenHandle.GetDimensions(queued.Font, row.Text, 1f);
                var dimensionsInt = new Vector2i(Math.Max(1, (int) MathF.Ceiling(dimensions.X)), Math.Max(1, (int) MathF.Ceiling(dimensions.Y)));
                // Slide a fixed-size view across the text. The stencil only covers the monitor sprite.
                var width = queued.Entity.Comp.MarqueeWidth;
                var padding = dimensionsInt.X > width ? width : 0;
                dimensionsInt.X += 2 * padding;

                if (row.Texture is null || row.Texture.Size != dimensionsInt)
                {
                    row.Texture?.Dispose();
                    row.Texture = _clyde.CreateRenderTarget(dimensionsInt,
                        new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8),
                        name: $"pirate-display-text-visuals-{queued.Entity.Owner.Id}");

                    var texture = row.Texture.Texture;
                    _sprite.LayerSetTexture(queued.Entity.Owner, row.Layer,
                        padding == 0 ? texture : MarqueeSlice(texture, 0, width));
                }
                _sprite.LayerSetOffset(queued.Entity.Owner, row.Layer, row.Offset);

                args.DrawingHandle.RenderInRenderTarget(row.Texture,
                    () =>
                    {
                        screenHandle.DrawString(font, new Vector2(padding, 0), row.Text);
                    },
                    Color.Transparent);
            }

            queued.Entity.Comp.Animation = null;
            _animationPlayer.Stop(queued.Entity.Owner, MarqueeKey);
            if (CreateMarqueeAnimation(queued.Entity) is { } animation)
            {
                queued.Entity.Comp.Animation = animation;
                _animationPlayer.Play(queued.Entity.Owner, animation, MarqueeKey);
            }
        }
    }

    private Animation? CreateMarqueeAnimation(Entity<DisplayTextVisualsComponent> ent)
    {
        var largestRowWidth = ent.Comp.Rows.Aggregate(0, (i, row) => Math.Max(i, row.Texture?.Size.X ?? 0));
        var width = ent.Comp.MarqueeWidth;
        if (largestRowWidth <= width)
            return null;

        var animationTime = ent.Comp.MarqueeRate * (largestRowWidth - 2 * width);

        var animation = new Animation
        {
            Length = animationTime,
        };

        foreach (var row in ent.Comp.Rows)
        {
            if (row.Texture is null || row.Texture.Size.X <= width)
                continue;

            animation.AnimationTracks.Add(new MarqueeTrack(_sprite, row.Layer, row.Texture.Texture, width)
            {
                KeyFrames =
                {
                    new AnimationTrackProperty.KeyFrame(0, 0f),
                    new AnimationTrackProperty.KeyFrame(row.Texture.Size.X - width, (float)animationTime.TotalSeconds),
                },
            });
        }

        return animation;
    }

    private static AtlasTexture MarqueeSlice(Texture texture, int left, int width)
        => new(texture, UIBox2.FromDimensions(left, 0, width, texture.Height));

    private sealed class MarqueeTrack(SpriteSystem sprite, Enum layer, Texture texture, int width) : AnimationTrackProperty
    {
        private int _left = -1;

        protected override void ApplyProperty(object context, object value)
        {
            if (value is not int left || left == _left)
                return;

            _left = left;
            sprite.LayerSetTexture((EntityUid) context, layer, MarqueeSlice(texture, left, width));
        }
    }
}
