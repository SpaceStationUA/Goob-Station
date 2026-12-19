// SPDX-FileCopyrightText: 2026 Pirate
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client.UserInterface.Systems.Chat;
using Content.Client.UserInterface.Systems.Chat.Widgets;
using Content.Shared.Chat;
using NUnit.Framework;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Tests._Pirate.Chat;

[TestFixture]
public sealed class CrewChatTest
{
    [Test]
    public void SearchUsesOnlyDisplayedTextAndActiveChannels()
    {
        var line = new ChatMessage(ChatChannel.Radio, "hidden", "[bold]Лікар[/bold] ШЛЮ[color=red]З[/color]", default, null);
        var start = new GameTick(2);

        Assert.That(ChatBox.MatchesSearch(start, start, line, ChatChannel.Radio, "шлюз"), Is.True);
        Assert.That(ChatBox.MatchesSearch(start, start, line, ChatChannel.Radio, "лікар"), Is.True);
        Assert.That(ChatBox.MatchesSearch(start, start, line, ChatChannel.Radio, "hidden"), Is.False);
        Assert.That(ChatBox.MatchesSearch(start, start, line, ChatChannel.Radio, "red"), Is.False);
        Assert.That(ChatBox.MatchesSearch(start, start, line, ChatChannel.Local, "шлюз"), Is.False);
        Assert.That(ChatBox.MatchesSearch(GameTick.Zero, start, line, ChatChannel.Radio, "шлюз"), Is.False);

        line.HideChat = true;
        Assert.That(ChatBox.MatchesSearch(start, start, line, ChatChannel.Radio, "шлюз"), Is.False);
        Assert.That(line.Read, Is.False);
    }

    [Test]
    public void DraftShowsChannelAndCaretButNeverInterpretsMarkup()
    {
        var draft = new ChatUIController.Draft("[bold]вітання", "Медичний", Color.Cyan, 6, 6, 6);
        Assert.That(draft.Format().ToString(), Is.EqualTo("[Медичний] [bold]│вітання"));

        var selected = draft with { Lower = 0 };
        Assert.That(selected.Format().ToString(), Is.EqualTo("[Медичний] [bold]вітання"));
    }
}
