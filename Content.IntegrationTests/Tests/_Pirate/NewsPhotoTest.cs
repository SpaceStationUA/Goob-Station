// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.IO;
using Content.Server._Pirate.MassMedia;
using Content.Server._Pirate.Photo;
using Content.Server.CartridgeLoader;
using Content.Server.CartridgeLoader.Cartridges;
using Content.Server.GameTicking;
using Content.Server.MassMedia.Components;
using Content.Server.MassMedia.Systems;
using Content.Shared.Access.Components;
using Content.Shared.CartridgeLoader;
using Content.Shared.CartridgeLoader.Cartridges;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.PDA;
using Content.Shared.Players.RateLimiting;
using Content.Shared.MassMedia.Components;
using Content.Shared.Station.Components;
using Robust.Shared.GameObjects;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class NewsPhotoTest
{
    [Test]
    public async Task PublishCopiesOneCurrentCardAndDeleteRemovesMedia()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var station = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<StationMemberComponent>(map.Grid.Owner).Station = station;
            var writer = em.SpawnAttachedTo("ComputerMassMedia", map.GridCoords);
            var actor = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player!, actor);
            var paper = em.SpawnAttachedTo("Paper", map.GridCoords);
            var card = em.SpawnAttachedTo("PhotoCard", map.GridCoords);
            var slots = server.System<ItemSlotsSystem>();
            Assert.That(slots.TryInsert(writer, "photo", paper, null), Is.False);
            Assert.That(slots.TryInsert(writer, "photo", card, null), Is.True);

            var articleList = em.GetComponent<StationNewsComponent>(station).Articles;
            var news = server.System<NewsSystem>();
            news.Update(0f);
            void Publish(NetEntity? photo)
            {
                em.EventBus.RaiseLocalEvent(writer, new NewsWriterPublishMessage("Репортаж", "Зміна почалась", photo)
                {
                    Actor = actor,
                    UiKey = NewsWriterUiKey.Key,
                });
            }

            var photo = em.GetNetEntity(card);
            Publish(photo);
            Assert.That(articleList, Is.Empty, "Publishing requires journalism access");
            em.RemoveComponent<AccessReaderComponent>(writer);
            var editor = em.GetComponent<NewsWriterComponent>(writer);
            em.EventBus.RaiseLocalEvent(writer, new NewsWriterSaveDraftMessage("Репортаж", "Зміна почалась")
            {
                Actor = actor,
                UiKey = NewsWriterUiKey.Key,
            });
            Publish(null);
            Assert.That(articleList, Is.Empty, "A stale editor must not publish an unexpected photo");
            Assert.That(editor.DraftContent, Is.EqualTo("Зміна почалась"));

            var data = em.GetComponent<PhotoCardComponent>(card);
            data.CaptureRound = server.System<GameTicker>().RoundId;
            data.ImageData = new byte[96 * 1024 + 1];
            Publish(photo);
            Assert.That(articleList, Is.Empty, "An invalid image must not consume the publication cooldown");
            using var png = new MemoryStream();
            using var pixel = new Image<Rgba32>(1, 1);
            pixel.SaveAsPng(png);
            data.ImageData = png.ToArray();
            data.IsArchivedAlbumPhoto = true;
            Publish(photo);
            Assert.That(articleList, Is.Empty);
            data.IsArchivedAlbumPhoto = false;
            Publish(photo);

            Assert.That(articleList, Has.Count.EqualTo(1));
            Assert.That(editor.DraftTitle, Is.Empty, "Publication clears the matching draft without a client reply");
            Assert.That(editor.DraftContent, Is.Empty);
            Assert.That(slots.GetItemOrNull(writer, "photo"), Is.Null);
            var id = articleList[0].Id;
            var media = em.GetComponent<StationNewsMediaComponent>(station);
            Assert.That(media.Entries[id].Photo, Is.EqualTo(data.ImageData));
            Assert.That(media.Entries[id].Photo, Is.Not.SameAs(data.ImageData));

            var pda = em.SpawnAttachedTo("PassengerPDA", map.GridCoords);
            var loader = server.System<CartridgeLoaderSystem>();
            Assert.That(loader.TryGetProgram<NewsReaderCartridgeComponent>(pda, out var reader), Is.True);
            var ui = server.System<SharedUserInterfaceSystem>();
            ui.OpenUi(pda, PdaUiKey.Key, actor);

            void Read(NewsReaderUiAction action, Guid articleId)
                => em.EventBus.RaiseLocalEvent(pda, new CartridgeUiMessage(new NewsReaderUiMessageEvent(action, articleId))
                {
                    Actor = actor,
                    UiKey = PdaUiKey.Key,
                });

            Read(NewsReaderUiAction.Like, id);
            Assert.That(media.Entries[id].Likes, Is.Zero, "The reader cartridge must be active");
            loader.ActivateProgram(pda, reader!.Value);
            Read(NewsReaderUiAction.Like, Guid.Empty);
            Assert.That(media.Entries[id].Likes, Is.Zero, "A stale article must not receive reactions");
            Read(NewsReaderUiAction.Like, id);
            Read(NewsReaderUiAction.Dislike, id);
            Assert.That(ui.TryGetUiState<NewsReaderBoundUserInterfaceState>(pda, PdaUiKey.Key, out var state), Is.True);
            Assert.That(state!.Article.Id, Is.EqualTo(id));
            Assert.That(state.HasPhoto, Is.True);
            Assert.That(state.HasReacted, Is.True);
            Assert.That(state.Likes, Is.EqualTo(1));
            Assert.That(state.Dislikes, Is.Zero);

            Read(NewsReaderUiAction.ViewPhoto, Guid.Empty);
            Read(NewsReaderUiAction.ViewPhoto, id);
            var limits = server.ResolveDependency<SharedPlayerRateLimitManager>();
            Assert.That(limits.CountAction(pair.Player!, "NewsPhotoView"), Is.EqualTo(RateLimitStatus.Allowed));
            Assert.That(limits.CountAction(pair.Player!, "NewsPhotoView"), Is.EqualTo(RateLimitStatus.Blocked));
            ui.CloseUi(pda, PdaUiKey.Key, actor);

            void Delete(Guid articleId)
            {
                em.EventBus.RaiseLocalEvent(writer, new NewsWriterDeleteMessage(0, articleId)
                {
                    Actor = actor,
                    UiKey = NewsWriterUiKey.Key,
                });
            }

            Delete(Guid.Empty);
            Assert.That(articleList, Has.Count.EqualTo(1));
            Delete(id);
            Assert.That(articleList, Is.Empty);
            Assert.That(media.Entries, Is.Empty);
        });
        await pair.CleanReturnAsync();
    }
}
