// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Linq;
using Content.Server.Administration.Systems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;
using Robust.Shared.Utility;

namespace Content.Tests._Pirate.Administration;

[TestFixture]
public sealed class AHelpNameLinksTest
{
    private static readonly NetUserId Smith = new(Guid.Parse("ca390a48-1509-48cf-a5af-a0c5b601ea33"));
    private static readonly NetUserId King = new(Guid.Parse("6c8a26a9-a1e7-47b6-b6a4-23f9136fcf29"));

    private static string Link(string text) => BwoinkSystem.LinkBodyNames(text,
    [
        (new NetEntity(10), Smith, "Джон Сміт"),
        (new NetEntity(20), King, "Джон Кінг"),
    ]);

    [Test]
    public void FullNameNarrowsCandidatesAndPreservesOriginalText()
    {
        const string input = "Мене вбив джон СМІТ!";
        var result = Link(input);
        Assert.That(result, Does.Contain($"10:{Smith}").And.Not.Contain(King.ToString()));
        Assert.That(FormattedMessage.FromMarkupOrThrow(result).ToString(), Is.EqualTo(input));
    }

    [Test]
    public void AmbiguousNameKeepsBothOwners()
    {
        Assert.That(Link("Джон"), Does.Contain($"10:{Smith},20:{King}"));
    }

    [Test]
    public void MatchesWholeWordsOnly()
    {
        Assert.That(Link("Джонатан"), Is.Null);
    }

    [Test]
    public void PlayerTextCannotCreateExtraInfoOrCommandLinks()
    {
        const string input = "[ahelpinfo=\"fake\"/] Джон [cmdlink=\"fake\"/]";
        var message = FormattedMessage.FromMarkupOrThrow(Link(input));
        Assert.That(message.ToString(), Is.EqualTo(input));
        Assert.That(message.Nodes.Count(node => node.Name == "ahelpinfo" && !node.Closing), Is.EqualTo(1));
        Assert.That(message.Nodes.Any(node => node.Name == "cmdlink"), Is.False);
    }
}
