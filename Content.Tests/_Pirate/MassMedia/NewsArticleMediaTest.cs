// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Pirate.MassMedia;
using NUnit.Framework;
using Robust.Shared.GameObjects;

namespace Content.Tests._Pirate.MassMedia;

[TestFixture]
public sealed class NewsArticleMediaTest
{
    [Test]
    public void ReactionsAreLimitedPerReaderAndArticle()
    {
        var first = new NewsArticleMedia(null);
        var second = new NewsArticleMedia(null);
        var reader = new EntityUid(1);
        var other = new EntityUid(2);
        Assert.That(first.TryReact(reader, true), Is.True);
        Assert.That(first.TryReact(reader, false), Is.False);
        Assert.That(first.TryReact(reader, true), Is.False);
        Assert.That(first.HasReacted(other), Is.False);
        Assert.That(first.TryReact(other, false), Is.True);
        Assert.That(second.HasReacted(reader), Is.False);
        Assert.That(second.TryReact(reader, false), Is.True);
        Assert.That(first.Likes, Is.EqualTo(1));
        Assert.That(first.Dislikes, Is.EqualTo(1));
        Assert.That(second.Likes, Is.Zero);
        Assert.That(second.Dislikes, Is.EqualTo(1));
    }
}
