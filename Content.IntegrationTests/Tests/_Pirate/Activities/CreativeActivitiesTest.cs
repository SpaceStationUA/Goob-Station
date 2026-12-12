// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Goobstation.Shared.Fax;
using Content.Goobstation.Shared.Paint;
using Content.Pirate.Server.CrewMedal;
using Content.Pirate.Shared.Clothing.Accessories;
using Content.Server.GameTicking;
using Content.Server.Instruments;
using Content.Shared._EstacaoPirata.Cards.Card;
using Content.Shared._EstacaoPirata.Cards.Stack;
using Content.Shared._Pirate.CrewMedal;
using Content.Shared._Pirate.Paint;
using Content.Shared.Access.Systems;
using Content.Shared.Fax;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Paper;
using Content.Shared.Storage;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._Pirate.Activities;

[TestFixture]
public sealed class CreativeActivitiesTest
{
    [Test]
    public async Task SharedCanvasPublishesOnlyVisibleLayersAndFlattensWhenSigned()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var artist = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player!, artist);
            var canvas = em.SpawnAttachedTo("PaintCanvas", map.GridCoords);
            var surface = em.GetComponent<PaintSurfaceComponent>(canvas);
            var brush = em.SpawnAttachedTo("Paintbrush", map.GridCoords);
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(artist, brush), Is.True);
            var ui = server.System<SharedUserInterfaceSystem>();
            ui.OpenUi(canvas, PaintUiKey.Key, artist);

            void Apply(PaintSessionAction action, int layer = 0)
                => em.EventBus.RaiseLocalEvent(canvas, new PaintSessionMessage(action, layer: layer)
                {
                    Actor = artist, UiKey = PaintUiKey.Key,
                });

            void Draw(int sequence, Color color)
                => em.EventBus.RaiseLocalEvent(canvas, new PaintStrokeMessage(sequence, color, 1,
                    PaintBrushStyle.Round, PaintShape.Freehand, false, sequence, [Vector2i.Zero])
                {
                    Actor = artist, UiKey = PaintUiKey.Key,
                });

            bool FaxCopyBlocked()
            {
                var copy = new GettingFaxedCopiedEvent(default, new FaxCopyMessage());
                em.EventBus.RaiseLocalEvent(canvas, ref copy);
                return copy.Handled;
            }

            Assert.That(FaxCopyBlocked(), Is.False);
            Draw(1, Color.Red);
            Apply(PaintSessionAction.Start);
            Apply(PaintSessionAction.Create);
            Assert.That(ui.TryGetUiState<PaintSessionState>(canvas, PaintUiKey.Key, out var state), Is.True);
            Assert.That(state!.Layers, Has.Length.EqualTo(2));
            Draw(2, Color.Blue);
            Assert.That(surface.Image!.GetPixel(0), Is.EqualTo(Color.Blue));
            Apply(PaintSessionAction.Toggle, 2);
            Assert.That(surface.Image.GetPixel(0), Is.EqualTo(Color.Red));
            Apply(PaintSessionAction.Toggle, 1);
            Assert.That(surface.Image.Pixels, Is.All.Zero);
            Assert.That(FaxCopyBlocked(), Is.True);
            Apply(PaintSessionAction.Toggle, 1);
            Assert.That(surface.Image.GetPixel(0), Is.EqualTo(Color.Red));

            var solo = em.SpawnAttachedTo("PaintCanvas", map.GridCoords);
            ui.OpenUi(solo, PaintUiKey.Key, artist);
            server.PlayerMan.SetAttachedEntity(pair.Player!, null);
            Assert.That(ui.IsUiOpen(canvas, PaintUiKey.Key, artist), Is.False);
            Assert.That(ui.IsUiOpen(solo, PaintUiKey.Key, artist), Is.True);
            Assert.That(ui.TryGetUiState<PaintSessionState>(canvas, PaintUiKey.Key, out state), Is.True);
            Assert.That(state!.Members.Single().Present, Is.False);
            server.PlayerMan.SetAttachedEntity(pair.Player!, artist);
            ui.OpenUi(canvas, PaintUiKey.Key, artist);

            em.EventBus.RaiseLocalEvent(canvas, new PaintFinishMessage("Світанок")
            {
                Actor = artist, UiKey = PaintUiKey.Key,
            });
            Assert.That(surface.Finished, Is.True);
            Assert.That(surface.Title, Is.EqualTo("Світанок"));
            Apply(PaintSessionAction.Toggle, 2);
            Assert.That(surface.Image.GetPixel(0), Is.EqualTo(Color.Red));
            Assert.That(ui.TryGetUiState<PaintSessionState>(canvas, PaintUiKey.Key, out state), Is.True);
            Assert.That(state!.Host.Valid, Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task GoFishContainsFourteenQuartetsAndSeparateReadOnlyRules()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var player = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var box = em.SpawnAttachedTo("GoFishCardDeckBox", map.GridCoords);
            em.EventBus.RaiseLocalEvent(box, new ActivateInWorldEvent(player, box, true));
            var contents = em.GetComponent<StorageComponent>(box).Container.ContainedEntities;
            var rules = em.GetComponent<PaperComponent>(contents.Single(id => em.HasComponent<PaperComponent>(id)));
            Assert.That(rules.EditingDisabled, Is.True);
            Assert.That(rules.Content, Does.Contain("Go Fish"));
            var stack = em.GetComponent<CardStackComponent>(contents.Single(id => em.HasComponent<CardStackComponent>(id)));
            Assert.That(stack.Cards, Has.Count.EqualTo(56));
            var cards = stack.Cards.Select(id => em.GetComponent<CardComponent>(id)).ToArray();
            Assert.That(cards.All(card => card.Flipped), Is.True);
            Assert.That(cards.Select(card => card.Name).Distinct().Count(), Is.EqualTo(56));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task MicrophoneHasTalkboxAlongsideTheOriginalVoices()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var mic = em.SpawnAttachedTo("MicrophoneInstrument", map.GridCoords);
            var voices = em.GetComponent<SwappableInstrumentComponent>(mic).InstrumentList;
            Assert.That(voices["Talkbox"], Is.EqualTo(((byte) 5, (byte) 110)));
            Assert.That(voices.Keys, Is.SupersetOf(new[] { "Aah", "Ooh", "Kweh", "Waa", "Wah" }));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CommandInscriptionIsLockedAtFirstWearAndKeptAfterMedalLoss()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var inventory = server.System<InventorySystem>();
            var hands = server.System<SharedHandsSystem>();
            var placer = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var hero = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var medal = em.SpawnAttachedTo("ClothingNeckGoldmedal", map.GridCoords);
            var award = em.GetComponent<CrewMedalComponent>(medal);
            const string reason = "[bold] Rescue";
            void Save(string text)
            {
                em.EventBus.RaiseLocalEvent(medal,
                    new CrewMedalReasonChangedMessage(text) { Actor = placer, UiKey = CrewMedalUiKey.Key });
            }

            Assert.That(hands.TryPickupAnyHand(placer, medal), Is.True);
            var ui = server.System<SharedUserInterfaceSystem>();
            ui.OpenUi(medal, CrewMedalUiKey.Key, placer);
            Save("Unapproved");
            Assert.That(award.Reason, Is.Null);
            var id = em.SpawnAttachedTo("CaptainIDCard", map.GridCoords);
            server.System<SharedAccessSystem>().TrySetTags(id, ["Command"]);
            Assert.That(inventory.TryEquip(placer, id, "id", force: true), Is.True);
            ui.OpenUi(medal, CrewMedalUiKey.Key, placer);
            Save(null!);
            Assert.That(award.Reason, Is.Null);
            Save(new string('a', CrewMedalState.MaxCharacters + 1));
            Assert.That(award.Reason, Is.Null);
            Save(reason);
            Assert.That(award.Reason, Is.EqualTo(reason));
            Assert.That(hands.TryDrop(placer, medal), Is.True);
            Assert.That(inventory.TryEquip(hero, medal, "neck", force: true), Is.True);
            var first = Identity.Name(hero, em);
            Assert.That(award.Recipient, Is.EqualTo(first));
            Assert.That(inventory.TryUnequip(hero, "neck", force: true), Is.True);
            Assert.That(inventory.TryEquip(placer, medal, "neck", force: true), Is.True);
            Assert.That(award.Recipient, Is.EqualTo(first));
            em.DeleteEntity(medal);
            var report = new RoundEndTextAppendEvent();
            em.EventBus.RaiseEvent(EventSource.Local, report);
            Assert.That(report.Text, Does.Contain(FormattedMessage.EscapeText(reason)));
            Assert.That(report.Text.IndexOf("Rescue"), Is.EqualTo(report.Text.LastIndexOf("Rescue")));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task AccessoryAwardsWhenBothAttachedAndWorn(bool wornFirst)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var inventory = server.System<InventorySystem>();
            var hero = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var jacket = em.SpawnAttachedTo("ClothingUniformJumpsuitColorGrey", map.GridCoords);
            var medal = em.SpawnAttachedTo("ClothingNeckMimemedal", map.GridCoords);
            var award = em.GetComponent<CrewMedalComponent>(medal);
            award.Reason = "";
            if (wornFirst)
                Assert.That(inventory.TryEquip(hero, jacket, "jumpsuit", force: true), Is.True);

            var system = server.System<ClothingAccessorySystem>();
            Assert.That(system.TryAttach((jacket, em.GetComponent<ClothingAccessoryHolderComponent>(jacket)),
                (medal, em.GetComponent<ClothingAccessoryComponent>(medal)), null), Is.True);
            if (!wornFirst)
            {
                Assert.That(award.Recipient, Is.Null);
                Assert.That(inventory.TryEquip(hero, jacket, "jumpsuit", force: true), Is.True);
            }

            Assert.That(award.Recipient, Is.EqualTo(Identity.Name(hero, em)));
            var starter = em.SpawnAttachedTo("ClothingNeckBronzeheart", map.GridCoords);
            Assert.That(inventory.TryEquip(hero, starter, "neck", force: true), Is.True);
            Assert.That(em.GetComponent<CrewMedalComponent>(starter).Recipient, Is.Null);
        });
        await pair.CleanReturnAsync();
    }
}
