// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Linq;
using Content.Server._Pirate.Discord;
using NUnit.Framework;

namespace Content.Tests._Pirate.Discord;

[TestFixture]
public sealed class DiscordPlayerListTest
{
    [Test]
    public void EmptyServerHasNoTable()
    {
        var payload = DiscordPlayerListSystem.FormatList([], DateTimeOffset.UnixEpoch);
        var embed = payload.Embeds.Single();
        Assert.That(embed.Title, Does.EndWith("0"));
        Assert.That(embed.Description, Does.Contain("нікого").And.Not.Contain("```"));
    }

    [Test]
    public void NamesAreSortedAndCannotBreakTheTable()
    {
        var payload = DiscordPlayerListSystem.FormatList(
        [
            ("Zed", 53, TimeSpan.FromSeconds(-1)),
            ("anna_1```\n@everyone", 9, new TimeSpan(1, 1, 7, 59)),
        ], DateTimeOffset.UnixEpoch);

        var text = payload.Embeds.Single().Description;
        Assert.That(text.IndexOf("anna_1", StringComparison.Ordinal), Is.LessThan(text.IndexOf("Zed", StringComparison.Ordinal)));
        Assert.That(text.Split("```"), Has.Length.EqualTo(3));
        Assert.That(text, Does.Contain("9 мс").And.Contain("25:07").And.Contain("0:00"));
        Assert.That(text, Does.Not.Contain("\n@everyone"));
        Assert.That(payload.AllowedMentions.Parse, Is.Empty);
    }

    [TestCase(100)]
    [TestCase(300)]
    public void LargeListsStayWithinOneEmbed(int count)
    {
        var players = Enumerable.Range(0, count)
            .Select(i => ($"Player{i:D10}", (short) 100, TimeSpan.FromHours(2)))
            .ToList();
        var embed = DiscordPlayerListSystem.FormatList(players, DateTimeOffset.UnixEpoch).Embeds.Single();
        Assert.That(embed.Description.Length, Is.LessThanOrEqualTo(4096));
        Assert.That(embed.Description, Does.EndWith("```"));
        if (count == 100)
            Assert.That(embed.Description, Does.Contain("Player0000000099"));
        else
            Assert.That(embed.Description, Does.Contain("ще гравців"));
    }

    [TestCase(10008, true)]
    [TestCase(10015, false)]
    [TestCase(10003, false)]
    public void OnlyADeletedMessageGetsReplaced(int code, bool replace)
    {
        Assert.That(DiscordPlayerListSystem.IsUnknownMessage($"{{\"code\":{code}}}"), Is.EqualTo(replace));
    }
}
