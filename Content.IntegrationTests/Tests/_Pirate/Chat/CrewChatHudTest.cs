// SPDX-FileCopyrightText: 2026 Pirate
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using Content.Client._Pirate.Chat;
using Content.Client.UserInterface.Systems.Chat;
using Content.Client.UserInterface.Systems.Chat.Widgets;
using Content.Goobstation.Shared.Emoting.Interactions;
using Content.Goobstation.UIKit.UserInterface.Controls;
using Content.Server.Chat.Systems;
using Content.Shared._Pirate.Emotes;
using Content.Shared.Chat;
using Content.Shared.IdentityManagement;
using Content.Shared.Mind;
using Content.Shared.Radio;
using Moq;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.Chat;

[TestFixture]
public sealed class CrewChatHudTest
{
    [Test]
    public async Task SearchJumpUsesScrolledLinesAndLeavesRepliesVisible()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        await pair.Client.WaitAssertion(() =>
        {
            // Headless fonts have zero height. Give the panel measurable rows and gaps.
            var font = new Mock<Font>();
            font.Setup(f => f.GetHeight(It.IsAny<float>())).Returns(18);
            font.Setup(f => f.GetLineHeight(It.IsAny<float>())).Returns(20);
            using var panel = new CustomOutputPanel
            {
                Stylesheet = new Stylesheet([StylesheetHelpers.Element<CustomOutputPanel>().Prop("font", font.Object)]),
            };
            panel.DoStyleUpdate();
            panel.Measure(new Vector2(400, 100));
            panel.Arrange(UIBox2.FromDimensions(0, 0, 400, 100));
            for (var i = 0; i < 20; i++)
                panel.AddText(i is 2 or 12 ? "Войд" : "відповідь");

            panel.ScrollToEntry(12);
            var y = panel.PixelHeight * 0.2f;
            Assert.That(panel.EntryAtPixel(new Vector2(10, y + 5)), Is.EqualTo(12));
            Assert.That(panel.EntryAtPixel(new Vector2(10, y + 19)), Is.Null);
            Assert.That(panel.EntryAtPixel(new Vector2(10, y + 25)), Is.EqualTo(13));
            Assert.That(panel.EntryAtPixel(new Vector2(500, y)), Is.Null);
            // Wrapping the input changes the space left for history. Keep a search result in view.
            panel.Measure(new Vector2(400, 60));
            panel.Arrange(UIBox2.FromDimensions(0, 0, 400, 60));
            Assert.That(panel.EntryAtPixel(new Vector2(10, y + 5)), Is.EqualTo(12));
            panel.ScrollToEntry(19);
            panel.Measure(new Vector2(400, 40));
            panel.Arrange(UIBox2.FromDimensions(0, 0, 400, 40));
            Assert.That(panel.EntryAtPixel(new Vector2(10, 39)), Is.EqualTo(19),
                "A reader following the tail must see the last line immediately after reflow.");
            panel.RemoveEntry(0);
            panel.ScrollToEntry(0);
            Assert.That(panel.EntryAtPixel(new Vector2(10, 5)), Is.EqualTo(0));
            panel.Clear();
            Assert.That(panel.EntryAtPixel(new Vector2(10, 5)), Is.Null);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ChatInputKeepsHistoryStableWhenSwitchingRadioChannels()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        await pair.Client.WaitAssertion(() =>
        {
            var localization = pair.Client.ResolveDependency<ILocalizationManager>();
            var culture = localization.DefaultCulture;
            try
            {
                localization.SetCulture(CultureInfo.GetCultureInfo("uk-UA"));
                CheckLayout(pair.Client.ProtoMan.Index<RadioChannelPrototype>("CorticalBorer"));
            }
            finally
            {
                localization.SetCulture(culture!);
            }
        });
        await pair.CleanReturnAsync();

        static void CheckLayout(RadioChannelPrototype longChannel)
        {
            using var screen = new LayoutContainer();
            using var box = new ResizableChatBox();
            screen.AddChild(box);
            LayoutContainer.SetAnchorAndMarginPreset(box, LayoutContainer.LayoutPreset.TopRight, margin: 10);
            LayoutContainer.SetMarginBottom(box, 360);
            var chat = box.ChatInput;
            var history = box.FindControl<CustomOutputPanel>("Contents");
            // Headless fonts report zero width. Give both the short and the long label real advances.
            var font = new Mock<Font>();
            font.Setup(f => f.GetCharMetrics(It.IsAny<Rune>(), It.IsAny<float>(), true))
                .Returns(new CharMetrics(0, 0, 8, 8, 18));
            chat.Stylesheet = new Stylesheet([StylesheetHelpers.Element<Label>().Prop("font", font.Object)]);
            chat.ChannelSelector.Popup.SetChannels(ChatSelectChannel.Local | ChatSelectChannel.Radio | ChatSelectChannel.OOC);
            foreach (var control in chat.ChannelSelector.Parent!.Children)
                control.Visible = true;
            chat.ChannelSelector.MinHeight = 30;
            chat.VoiceRadio.MinHeight = 30;
            chat.FilterButton.MinSize = new Vector2(32, 30);

            foreach (var width in new[] { 780, 465, 780 })
            {
                box.SetLeftMargin(-width - 10);
                float? historyHeight = null;
                foreach (var channel in new[] { null, longChannel, null })
                {
                    chat.ChannelSelector.UpdateChannelSelectButton(ChatSelectChannel.Radio, channel);
                    // This detached HUD has no frame loop to propagate the label's invalidation.
                    for (Control? control = chat.ChannelSelector.Label; control != null; control = control.Parent)
                        control.InvalidateMeasure();
                    screen.Measure(new Vector2(1280, 720));
                    screen.Arrange(UIBox2.FromDimensions(0, 0, 1280, 720));
                    Assert.That(box.Width, Is.EqualTo(width));
                    Assert.That(box.Rect.Right, Is.EqualTo(1270));
                    historyHeight ??= history.Height;
                    Assert.That(history.Height, Is.Positive.And.EqualTo(historyHeight.Value));
                    Assert.That(chat.ChannelSelector.Width > 75, Is.EqualTo(channel != null));
                    var input = chat.Input;
                    Assert.That(input.Width, Is.GreaterThanOrEqualTo(150));
                    Assert.That(input.GlobalPosition.Y >= chat.ChannelSelector.GlobalPosition.Y + chat.ChannelSelector.Height,
                        Is.EqualTo(width == 465));
                    Assert.That(input.GlobalPosition.X + input.Width, Is.LessThanOrEqualTo(chat.SearchButton.GlobalPosition.X));
                    Assert.That(chat.FilterButton.GlobalPosition.X + chat.FilterButton.Width, Is.LessThanOrEqualTo(box.Rect.Right));
                }
            }
        }
    }

    [Test]
    public async Task SeparatedHudCanShrinkChatAtDoubleScale()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        await pair.Client.WaitAssertion(() =>
        {
            // 3840 physical pixels at 200%. Both splits need the same units for their two children.
            using var screen = new ChatSplitContainer { SplitWidth = 0, StretchDirection = SplitContainer.SplitStretchDirection.TopLeft };
            var sidebar = new DoubleScalePanel();
            var rows = new ChatSplitContainer { Orientation = SplitContainer.SplitOrientation.Vertical };
            var chat = new DoubleScalePanel { MinSize = new Vector2(446, 225), VerticalExpand = true };
            screen.AddChild(new Control { HorizontalExpand = true });
            screen.AddChild(sidebar);
            sidebar.AddChild(rows);
            rows.AddChild(new Control { MinSize = new Vector2(300, 190) });
            rows.AddChild(chat);

            var bounds = UIBox2.FromDimensions(0, 0, 1920, 1000);
            screen.Measure(bounds.Size);
            screen.Arrange(bounds);
            Assert.That(screen.DesiredSize, Is.EqualTo(new Vector2(446, 190 + rows.SplitWidth + 225)));
            foreach (var width in new[] { 920, 628 })
            {
                screen.SplitCenter = bounds.Width - width;
                screen.Measure(bounds.Size);
                screen.Arrange(bounds);
                Assert.That(chat.Width, Is.EqualTo(width));
            }
        });
        await pair.CleanReturnAsync();
    }

    private sealed class DoubleScalePanel : Control
    {
        public override float UIScale => 2f;
    }

    [Test]
    public async Task EmoteWheelHidesInteractionsBehindWalls()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.EntMan;
        var targets = server.System<EmoteTargetSystem>();
        var interactions = server.System<EmoteInteractionsSystem>();
        EntityUid player = default;
        EntityUid target = default;
        EntityUid wall = default;
        await server.WaitAssertion(() =>
        {
            var maps = server.System<SharedMapSystem>();
            maps.SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
            maps.SetTile(map.Grid, new Vector2i(2, 0), map.Tile.Tile);
            player = entities.SpawnAttachedTo("MobHuman", map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            target = entities.SpawnAttachedTo("MobHuman", map.GridCoords.Offset(new Vector2(2.5f, 0.5f)));
            Assert.That(interactions.GetInteractions(player, target), Is.Not.Empty);
            wall = entities.SpawnAttachedTo("WallSolid", map.GridCoords.Offset(new Vector2(1.5f, 0.5f)));
        });
        await pair.RunTicksSync(2);
        await server.WaitAssertion(() =>
        {
            Assert.That(targets.CanTarget(player, wall), Is.True);
            Assert.That(targets.CanTarget(player, target), Is.False);
            Assert.That(interactions.GetInteractions(player, target), Is.Empty);
            entities.DeleteEntity(wall);
        });
        await pair.RunTicksSync(2);
        await server.WaitAssertion(() => Assert.That(interactions.GetInteractions(player, target), Is.Not.Empty));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TargetedGesturesUseApparentIdentityAndAnnouncementsKeepChatDelivery()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var client = pair.Client;
        var map = await pair.CreateTestMap();
        var entities = server.EntMan;
        EntityUid player = default;
        EntityUid target = default;
        NetEntity netTarget = default;
        const string alias = "Видимийматрос";
        const string announcement = "Оголошеннядляекіпажу";

        await server.WaitAssertion(() =>
        {
            player = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            var minds = server.System<SharedMindSystem>();
            minds.TransferTo(minds.CreateMind(pair.Player!.UserId), player);
            target = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            netTarget = entities.GetNetEntity(target);
        });
        await pair.RunTicksSync(10);

        await server.WaitAssertion(() =>
        {
            var menu = server.System<EmoteTargetSystem>();
            var far = entities.SpawnAttachedTo("Pen", new EntityCoordinates(map.Grid.Owner, 100f, 0f));
            Assert.That(menu.CanTarget(player, far), Is.False);
            Assert.That(menu.CanTarget(player, target), Is.True);

            var identity = Identity.Entity(target, entities);
            Assert.That(identity, Is.Not.EqualTo(target));
            server.System<MetaDataSystem>().SetEntityName(identity, alias);

            var chat = server.System<ChatSystem>();
            Assert.That(chat.TryEmoteWithChat(player, "WaveTargeted"), Is.False);
            chat.DispatchGlobalAnnouncement(announcement, playSound: false);
        });

        await client.WaitPost(() => client.EntMan.RaisePredictiveEvent(new PlayEmoteMessage("WaveTargeted", netTarget)));
        await pair.RunTicksSync(20);
        await client.WaitAssertion(() =>
        {
            var history = client.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>().History;
            Assert.That(history.Any(entry => entry.Msg.Channel == ChatChannel.Emotes &&
                !entry.Msg.IsAnnouncement && entry.Msg.Message.Contains(alias)), Is.True);
            Assert.That(history.Count(entry => entry.Msg.Channel == ChatChannel.Radio &&
                entry.Msg.IsAnnouncement && entry.Msg.Message == announcement), Is.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }
}
