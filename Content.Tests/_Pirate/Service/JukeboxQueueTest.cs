// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.Audio.Jukebox;
using NUnit.Framework;
using Robust.Shared.GameObjects;

namespace Content.Tests._Pirate.Service;

[TestFixture]
public sealed class JukeboxQueueTest
{
    [Test]
    public void QueueRejectsAmbiguousSourcesAndLimitsSize()
    {
        var queue = new JukeboxQueue();
        Assert.That(queue.Add(default), Is.False);
        Assert.That(queue.Add(new JukeboxTrack("song", new NetEntity(3))), Is.False);
        var track = new JukeboxTrack("song", null);
        for (var i = 0; i < JukeboxQueue.Limit; i++)
            Assert.That(queue.Add(track), Is.True);
        Assert.That(queue.Add(track), Is.False);
    }

    [Test]
    public void EjectAndConcurrentEditsPreserveTheRemainingOrder()
    {
        var queue = new JukeboxQueue();
        var first = new JukeboxTrack("first", null);
        var second = new JukeboxTrack("second", null);
        var record = new NetEntity(42);
        var vinyl = new JukeboxTrack(null, record);
        foreach (var entry in new[] { first, vinyl, second, vinyl })
            queue.Add(entry);

        Assert.That(queue.RemoveRecord(record), Is.True);
        Assert.That(queue.Edit(1, vinyl, 0), Is.False);
        Assert.That(queue.Edit(0, first, -1), Is.False);
        Assert.That(queue.Edit(1, second, -1), Is.True);
        Assert.That(queue.TryTake(out var next), Is.True);
        Assert.That(next, Is.EqualTo(second));
        Assert.That(queue.Edit(0, first, 0), Is.True);
        Assert.That(queue.TryTake(out _), Is.False);
    }
}
