// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Client.Paper.UI;
using Content.Goobstation.Shared.Paint;
using Content.Shared._Pirate.Paper;
using Content.Shared.Paper;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.GameStates;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.Paper;

[TestFixture]

public sealed class PaperDrawingPreviewTest
{
    [TestCase("Paper", 8, 9)]
    [TestCase("PaperNanoTaskItem", 6, 8)]
    public async Task DrawingUpdatesTheSprite(string prototype, int width, int height)
    {
        const string preview = "paper-drawing-preview";
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var client = pair.Client;

        await client.WaitAssertion(() =>
        {
            var entities = client.EntMan;
            var sprites = client.System<SpriteSystem>();
            var paper = entities.Spawn(prototype);
            var surface = entities.GetComponent<PaintSurfaceComponent>(paper);
            Assert.That(sprites.LayerMapTryGet(paper, preview, out _, false), Is.False);

            var pixels = new byte[surface.Size.X * surface.Size.Y];
            pixels[0] = 1;
            var fullState = new PaintSurfaceComponentState(surface.Size, [Color.White, Color.Red], pixels, false, null, null);
            var update = new ComponentHandleState(fullState, null);
            entities.EventBus.RaiseComponentEvent(paper, surface, ref update);

            Assert.That(sprites.TryGetLayer(paper, preview, out var layer, false), Is.True);
            Assert.That(layer!.Visible, Is.True);
            Assert.That(layer.Texture?.Size, Is.EqualTo(new Vector2i(width, height)));
            Assert.That(sprites.LayerMapTryGet(paper, preview, out var previewIndex, false), Is.True);
            Assert.That(sprites.LayerMapTryGet(paper, PaperVisualLayers.Stamp, out var stampIndex, false), Is.True);
            Assert.That(previewIndex, Is.LessThan(stampIndex));

            var chunk = new byte[PaintChunks.ChunkSize * PaintChunks.ChunkSize];
            var delta = new PaintSurfaceComponentDeltaState(null, new() { [0] = chunk }, false, null, null);
            update = new ComponentHandleState(delta, null);
            entities.EventBus.RaiseComponentEvent(paper, surface, ref update);
            Assert.That(layer.Visible, Is.False);

            chunk[0] = 1;
            entities.EventBus.RaiseComponentEvent(paper, surface, ref update);
            Assert.That(layer.Visible, Is.True);

            entities.DeleteEntity(paper);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DiaryPlacesTheTwoDrawingsOnSeparatePages()
    {
        const string leftKey = "diary-drawing-left";
        const string rightKey = "diary-drawing-right";
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var client = pair.Client;

        await client.WaitAssertion(() =>
        {
            var entities = client.EntMan;
            var sprites = client.System<SpriteSystem>();
            var diary = entities.Spawn("Diary");
            var cover = entities.GetComponent<DiaryCoverComponent>(diary);
            var surface = entities.GetComponent<PaintSurfaceComponent>(diary);
            var image = new PaintImage(surface.Size.X, surface.Size.Y, Color.White);
            image.Pixels[0] = image.FindOrAddColor(Color.Red, out _);
            var painted = new PaintSurfaceComponentState(image.Size, image.Palette.ToArray(), image.Pixels, false, null, null);
            var update = new ComponentHandleState(painted, null);
            var changed = new DiaryCoverChangedEvent();

            cover.Open = true;
            entities.EventBus.RaiseLocalEvent(diary, ref changed);
            entities.EventBus.RaiseComponentEvent(diary, surface, ref update);
            Assert.That(sprites.TryGetLayer(diary, leftKey, out var left, false), Is.True);
            Assert.That(left!.Visible, Is.True);
            Assert.That(sprites.LayerMapTryGet(diary, rightKey, out _, false), Is.False);

            cover.CurrentPage = 1;
            entities.EventBus.RaiseLocalEvent(diary, ref changed);
            Assert.That(left.Visible, Is.False);
            Assert.That(sprites.TryGetLayer(diary, rightKey, out var right, false), Is.True);
            Assert.That(right!.Visible, Is.True);

            cover.FacingPageDrawing = PaintImageCodec.Encode(image);
            entities.EventBus.RaiseLocalEvent(diary, ref changed);
            Assert.That(left.Visible && right.Visible, Is.True);
            Assert.That(left.Offset, Is.EqualTo(new Vector2(-7.5f / EyeManager.PixelsPerMeter, 0f)));
            Assert.That(right.Offset, Is.EqualTo(new Vector2(5.5f / EyeManager.PixelsPerMeter, 0f)));
            Assert.That(sprites.LayerMapTryGet(diary, "paper-drawing-preview", out _, false), Is.False);

            cover.Open = false;
            entities.EventBus.RaiseLocalEvent(diary, ref changed);
            Assert.That(left.Visible || right.Visible, Is.False);
            entities.DeleteEntity(diary);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DiarySendsTheDrawingFromTheFacingPage()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var diary = entities.Spawn("Diary");
            var cover = entities.GetComponent<DiaryCoverComponent>(diary);
            var pages = entities.GetComponent<PaperPagesComponent>(diary);
            var surface = entities.GetComponent<PaintSurfaceComponent>(diary);
            var image = new PaintImage(surface.Size.X, surface.Size.Y, Color.White);
            image.Pixels[0] = image.FindOrAddColor(Color.Red, out _);
            var drawing = PaintImageCodec.Encode(image);
            server.System<PaperSystem>().SetContent(diary, PaperPageFormat.Encode([
                new PaperPage { Drawing = drawing },
                new PaperPage { Content = "Entry" },
                new PaperPage(),
            ]));

            Assert.That(cover.PageLeft, Is.False);
            Assert.That(cover.PageRight, Is.True);
            Assert.That(cover.FacingPageDrawing, Is.Empty);

            pages.CurrentPage = 1;
            var pageChanged = new PaperPageChangedEvent(1);
            entities.EventBus.RaiseLocalEvent(diary, ref pageChanged);
            Assert.That(cover.CurrentPage, Is.EqualTo(1));
            Assert.That(cover.FacingPageDrawing, Is.EqualTo(drawing));

            pages.CurrentPage = 2;
            pageChanged = new PaperPageChangedEvent(2);
            entities.EventBus.RaiseLocalEvent(diary, ref pageChanged);
            Assert.That(cover.CurrentPage, Is.EqualTo(2));
            Assert.That(cover.FacingPageDrawing, Is.Empty);
            Assert.That(cover.PageLeft || cover.PageRight, Is.False);
            entities.DeleteEntity(diary);
        });

        await pair.CleanReturnAsync();
    }
}
