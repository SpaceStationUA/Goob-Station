// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Client.Paper.UI;
using Content.Goobstation.Shared.Paint;
using Content.Shared._Pirate.Paper;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Client._Pirate.Paper;

/// <summary>
/// Shows the ink from a drawing on the paper's item sprite.
/// </summary>
public sealed partial class PaperDrawingPreviewSystem : EntitySystem
{
    private const string PreviewLayer = "paper-drawing-preview";
    private const string DiaryLeftLayer = "diary-drawing-left";
    private const string DiaryRightLayer = "diary-drawing-right";
    private static readonly Vector2i DiaryPageSize = new(9, 12);

    [Dependency] private IClyde _clyde = default!;
    [Dependency] private SpriteSystem _sprite = default!;

    private Rgba32[] _previewBuffer = Array.Empty<Rgba32>();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PaperVisualsComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<PaperVisualsComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<PaperVisualsComponent, PaintSurfaceUpdatedEvent>(OnPaintUpdated);
    }

    private void OnStartup(Entity<PaperVisualsComponent> ent, ref ComponentStartup args)
    {
        UpdatePreview(ent);
    }

    private void OnPaintUpdated(Entity<PaperVisualsComponent> ent, ref PaintSurfaceUpdatedEvent args)
    {
        if (ent.Comp.Running)
            UpdatePreview(ent);
    }

    private void OnShutdown(Entity<PaperVisualsComponent> ent, ref ComponentShutdown args)
    {
        // An interaction animation can keep a copy of the sprite after the paper is deleted.
        // Drop this layer's reference and let Clyde release the texture when no sprite uses it.
        _sprite.RemoveLayer(ent.Owner, PreviewLayer, false);
        _sprite.RemoveLayer(ent.Owner, DiaryLeftLayer, false);
        _sprite.RemoveLayer(ent.Owner, DiaryRightLayer, false);
    }

    private void UpdatePreview(EntityUid uid)
    {
        if (TryComp<DiaryCoverComponent>(uid, out var diary))
        {
            UpdateDiaryPreview((uid, diary), updateFacingPage: false);
            return;
        }

        if (!TryComp<PaintSurfaceComponent>(uid, out var surface) || surface.Image is not { } image
            || !TryComp<SpriteComponent>(uid, out var sprite) || !_sprite.TryGetLayer((uid, sprite), 0, out var paper, false))
            return;

        SetPreview((uid, sprite), PreviewLayer, image, paper.PixelSize, GetPreviewArea(paper.State.Name));
    }

    public void UpdateDiaryPreview(Entity<DiaryCoverComponent> ent, bool updateFacingPage = true)
    {
        if (!TryComp<PaintSurfaceComponent>(ent, out var surface) || !TryComp<SpriteComponent>(ent, out var sprite)
            || !_sprite.TryGetLayer((ent.Owner, sprite), DiaryCoverLayers.Cover, out var cover, false))
            return;

        var currentIsRight = ent.Comp.CurrentPage % 2 != 0;
        var left = (DiaryPageSize, new Vector2i(4, 10));
        var right = (DiaryPageSize, new Vector2i(17, 10));
        var live = ent.Comp.Open ? surface.Image : null;
        SetPreview((ent.Owner, sprite), currentIsRight ? DiaryRightLayer : DiaryLeftLayer, live,
            cover.PixelSize, currentIsRight ? right : left);

        // Strokes only change the live page. Decode the facing page when the cover state changes.
        if (!updateFacingPage)
            return;

        var facing = ent.Comp.Open ? PaintImageCodec.Decode(ent.Comp.FacingPageDrawing, surface.Size) : null;
        SetPreview((ent.Owner, sprite), currentIsRight ? DiaryLeftLayer : DiaryRightLayer, facing,
            cover.PixelSize, currentIsRight ? left : right);
    }

    private void SetPreview(Entity<SpriteComponent> sprite, string layer, PaintImage? image, Vector2i frameSize,
        (Vector2i Size, Vector2i Origin) area)
    {
        var spriteEnt = sprite.AsNullable();
        var (size, origin) = area;
        var hasLayer = _sprite.LayerMapTryGet(spriteEnt, layer, out var index, false);
        var pixelCount = size.X * size.Y;
        if (_previewBuffer.Length < pixelCount)
            _previewBuffer = new Rgba32[pixelCount];

        if (image == null || !DownsampleInk(image, size, _previewBuffer))
        {
            if (hasLayer)
                _sprite.LayerSetVisible(spriteEnt, index, false);

            return;
        }

        var texture = hasLayer ? sprite.Comp[index].Texture as OwnedTexture : null;
        if (texture == null || texture.Size != size)
        {
            texture = _clyde.CreateBlankTexture<Rgba32>(size, layer);

            if (hasLayer)
                _sprite.LayerSetTexture(spriteEnt, index, texture);
        }

        texture.SetSubImage(Vector2i.Zero, size, new ReadOnlySpan<Rgba32>(_previewBuffer, 0, pixelCount));
        if (!hasLayer)
        {
            // Stamps must still render above the drawing.
            var beforeStamp = _sprite.LayerMapTryGet(spriteEnt, PaperVisualLayers.Stamp, out var stamp, false)
                ? (int?) stamp
                : null;
            index = _sprite.AddTextureLayer(spriteEnt, texture, beforeStamp);
            _sprite.LayerMapSet(spriteEnt, layer, index);
        }

        var center = (Vector2) origin + (Vector2) size / 2f - (Vector2) frameSize / 2f;
        _sprite.LayerSetOffset(spriteEnt, index, center * new Vector2(1f, -1f) / EyeManager.PixelsPerMeter);
        _sprite.LayerSetVisible(spriteEnt, index, true);
    }

    // The top-left pixel and size of an area inside each paper sprite's edges.
    private static (Vector2i Size, Vector2i Origin) GetPreviewArea(string? state)
    {
        return state switch
        {
            "paper_dotmatrix" => (new(8, 8), new(12, 13)),
            "paper_receipt" => (new(6, 8), new(14, 12)),
            "paper_receipt_horizontal" => (new(8, 7), new(14, 13)),
            "nanotrasen_card" or "syndicate_card" or "hitman_card" => (new(8, 6), new(12, 13)),
            "sticky_note" => (new(7, 9), new(14, 12)),
            _ => (new(8, 9), new(12, 13)),
        };
    }

    private static bool DownsampleInk(PaintImage image, Vector2i size, Rgba32[] pixels)
    {
        var hasInk = false;
        for (var y = 0; y < size.Y; y++)
        {
            var top = y * image.Height / size.Y;
            var bottom = Math.Max(top + 1, (y + 1) * image.Height / size.Y);
            for (var x = 0; x < size.X; x++)
            {
                var left = x * image.Width / size.X;
                var right = Math.Max(left + 1, (x + 1) * image.Width / size.X);
                var red = 0;
                var green = 0;
                var blue = 0;
                var inkCount = 0;

                for (var sourceY = top; sourceY < bottom; sourceY++)
                {
                    for (var sourceX = left; sourceX < right; sourceX++)
                    {
                        var entry = image.Pixels[sourceY * image.Width + sourceX];
                        if (entry == 0 || entry >= image.Palette.Count)
                            continue;

                        var color = image.Palette[entry];
                        red += color.RByte;
                        green += color.GByte;
                        blue += color.BByte;
                        inkCount++;
                    }
                }

                var index = y * size.X + x;
                if (inkCount == 0)
                {
                    pixels[index] = default;
                    continue;
                }

                // Keep thin lines visible even when ink covers only part of a preview pixel.
                var area = (right - left) * (bottom - top);
                var alpha = (byte) (128 + 127 * inkCount / area);
                pixels[index] = new Rgba32((byte) (red / inkCount), (byte) (green / inkCount), (byte) (blue / inkCount), alpha);
                hasInk = true;
            }
        }

        return hasInk;
    }
}
