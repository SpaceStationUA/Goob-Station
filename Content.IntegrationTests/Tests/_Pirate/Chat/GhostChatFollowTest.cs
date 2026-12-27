// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using System.Text;
using Content.Client.UserInterface.Systems.Chat;
using Content.Client.UserInterface.Systems.Chat.Widgets;
using Content.Goobstation.UIKit.UserInterface.Controls;
using Content.Server.Chat.Systems;
using Content.Shared.Chat;
using Content.Shared.Follower.Components;
using Content.Shared.Mind;
using Moq;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._Pirate.Chat;

[TestFixture]
public sealed class GhostChatFollowTest
{
    [TestCase("MobObserver", true)]
    [TestCase("AdminObserver", true)]
    [TestCase("MobHuman", false)]
    public async Task OnlyGhostsCanFollowTheOriginalLoocLine(string observerPrototype, bool follows)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var (server, client) = pair;
        var map = await pair.CreateTestMap();
        var speaker = await server.AddDummySession("Speaker");
        await pair.RunTicksSync(5);
        var em = server.EntMan;
        EntityUid user = default, author = default;
        await server.WaitAssertion(() =>
        {
            var minds = server.System<SharedMindSystem>();
            user = em.SpawnAttachedTo(observerPrototype, map.GridCoords);
            author = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            minds.TransferTo(minds.CreateMind(pair.Player!.UserId), user);
            minds.TransferTo(minds.CreateMind(speaker.UserId), author);
        });
        await pair.RunTicksSync(10);
        await server.WaitAssertion(() => server.System<ChatSystem>()
            .TrySendInGameOOCMessage(author, "Матрос", InGameOOCChatType.Looc, false, player: speaker));
        await pair.RunTicksSync(10);

        ChatBox box = default!;
        CustomOutputPanel contents = default!, results = default!;
        await client.WaitAssertion(() =>
        {
            var chat = client.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>();
            var looc = chat.History.Last(entry => entry.Msg.Channel == ChatChannel.LOOC).Msg;
            Assert.That(looc.SenderAttachedAt, Is.Not.Null);
            chat.History.Clear();
            box = new ChatBox();
            contents = box.FindControl<CustomOutputPanel>("Contents");
            results = box.FindControl<CustomOutputPanel>("SearchResults");

            // Headless fonts have no measurable glyphs.
            var font = new Mock<Font>();
            font.Setup(f => f.GetHeight(It.IsAny<float>())).Returns(18);
            font.Setup(f => f.GetLineHeight(It.IsAny<float>())).Returns(20);
            font.Setup(f => f.GetCharMetrics(It.IsAny<Rune>(), It.IsAny<float>(), It.IsAny<bool>()))
                .Returns(new CharMetrics(0, 0, 8, 8, 18));
            // The detached chat has no layout pass when the visible panel changes.
            void Layout(CustomOutputPanel panel)
            {
                panel.Stylesheet = new Stylesheet([StylesheetHelpers.Element<CustomOutputPanel>().Prop("font", font.Object)]);
                panel.DoStyleUpdate();
                panel.Measure(new Vector2(800, 300));
                panel.Arrange(UIBox2.FromDimensions(0, 0, 800, 300));
            }

            Layout(contents);
            chat.ProcessChatMessage(looc, speechBubble: false);
            chat.ProcessChatMessage(new ChatMessage(ChatChannel.LOOC, "?", "Невідомий", looc.SenderEntity, null),
                speechBubble: false);
            chat.ProcessChatMessage(new ChatMessage(ChatChannel.LOOC, "!", "Попередній гравець", looc.SenderEntity, null)
            {
                SenderAttachedAt = GameTick.Zero,
            }, speechBubble: false);
            box.FindControl<LineEdit>("SearchInput").SetText("Матрос", invokeEvent: true);
            Layout(results);
            box.UpdateSearchResults();
            Assert.That(results.EntryCount, Is.EqualTo(1));
            Assert.That(results.EntryAtPixel(new Vector2(5, 5)), Is.EqualTo(0));
        });

        await Click(results, 5);
        await client.WaitAssertion(() =>
        {
            Assert.That(results.Visible, Is.False);
            Assert.That(contents.Visible, Is.True);
            box.Measure(new Vector2(800, 360));
            box.Arrange(UIBox2.FromDimensions(0, 0, 800, 360));
            Assert.That(contents.EntryAtPixel(new Vector2(5, 5), textOnly: true), Is.EqualTo(0));
            Assert.That(contents.EntryAtPixel(new Vector2(5, 25), textOnly: true), Is.EqualTo(1));
            Assert.That(contents.EntryAtPixel(new Vector2(5, 45), textOnly: true), Is.EqualTo(2));
        });
        await Click(contents, 25); // Anonymous line with a valid source for speech bubbles.
        await Click(contents, 45); // Same body, different attachment.
        await Click(contents, 5, drag: true);
        await pair.RunTicksSync(10);
        await server.WaitAssertion(() => Assert.That(em.HasComponent<FollowerComponent>(user), Is.False));

        await Click(contents, 5);
        await pair.RunTicksSync(10);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.HasComponent<FollowerComponent>(user), Is.EqualTo(follows));
            if (follows)
                Assert.That(em.GetComponent<TransformComponent>(user).ParentUid, Is.EqualTo(author));
        });
        await client.WaitPost(() => box.Dispose());
        await pair.CleanReturnAsync();

        async Task Click(Control control, int y, bool drag = false)
        {
            foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
            {
                var pos = new Vector2(drag && state == BoundKeyState.Up ? 25 : 5, y);
                await client.DoGuiEvent(control, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, state,
                    new ScreenCoordinates(pos, default), false, pos, pos));
            }
        }
    }
}
