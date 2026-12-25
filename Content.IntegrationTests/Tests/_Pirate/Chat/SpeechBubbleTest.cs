// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Client.Chat.UI;
using Content.Client.UserInterface.Systems.Chat;
using Content.Shared.Chat;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._Pirate.Chat;

[TestFixture]
public sealed class SpeechBubbleTest
{
    [Test]
    public async Task HiddenBubblesExpireAfterTheQueueDrains()
    {
        // Isolate the client's message queues from other chat tests.
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Fresh = true, Dirty = true });
        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            var chat = client.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>();
            var viewport = new LayoutContainer();
            chat.SetSpeechBubbleRoot(viewport);
            var root = viewport.Children.Single();
            var position = client.ResolveDependency<IEyeManager>().CurrentEye.Position;
            var first = client.EntMan.Spawn(null, position);
            var second = client.EntMan.Spawn(null, position);

            SpeechBubble Speak(EntityUid sender)
            {
                var source = client.EntMan.GetNetEntity(sender);
                chat.ProcessChatMessage(new ChatMessage(ChatChannel.Emotes, "waves", "waves", source, null, hideChat: true));
                chat.FrameUpdate(default);
                return root.Children.OfType<SpeechBubble>().Last();
            }

            var removed = Speak(first);
            var remaining = Speak(second);
            Assert.That(remaining, Is.Not.SameAs(removed));

            // Drain both 0.24 s cooldowns. Visibility must still refresh without a new message.
            chat.FrameUpdate(new FrameEventArgs(1f));
            Assert.That(remaining.Visible, Is.True);
            removed.Visible = remaining.Visible = false;
            chat.FrameUpdate(default);
            Assert.That(remaining.Visible, Is.False);
            chat.FrameUpdate(new FrameEventArgs(0.15f));
            Assert.That(remaining.Visible, Is.True);
            removed.Visible = remaining.Visible = false;

            client.EntMan.DeleteEntity(first);
            chat.FrameUpdate(default);
            Assert.That(removed.Disposed, Is.True);
            Assert.That(remaining.Disposed, Is.False);

            chat.ExpireSpeechBubbles(TimeSpan.MaxValue);
            Assert.That(remaining.Disposed, Is.True);
            client.EntMan.DeleteEntity(second);
            root.Orphan();
        });
        await pair.CleanReturnAsync();
    }
}
