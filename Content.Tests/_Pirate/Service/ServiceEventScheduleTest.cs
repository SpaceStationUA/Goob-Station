// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using Content.Server._Pirate.Service;
using NUnit.Framework;

namespace Content.Tests._Pirate.Service;

[TestFixture]
public sealed class ServiceEventScheduleTest
{
    [Test]
    public void OnlyOneAnnouncementPerStation()
    {
        var board = new ServiceEventSchedule();
        var now = TimeSpan.FromMinutes(5);
        var duration = TimeSpan.FromMinutes(45);
        var end = now + duration;
        Assert.That(board.Select(0, "Concert", now, duration), Is.True);
        Assert.That(board.Select(0, "Concert", now, duration), Is.False, "Stale selection cancelled an event");
        Assert.That(board.Select(1, "Feast", now, duration), Is.False);
        Assert.That(board.Advance(end - TimeSpan.FromSeconds(1), out _), Is.False);
        Assert.That(board.Select(1, "Concert", end, duration), Is.False);
        Assert.That(board.Advance(end, out var announcement), Is.True);
        Assert.That(announcement, Is.EqualTo("Concert"));
        Assert.That(board.Advance(end, out _), Is.False);
        Assert.That(board.Select(2, "Feast", end, duration), Is.False);
        Assert.That(board.Advance(end + TimeSpan.FromMinutes(5), out announcement), Is.True);
        Assert.That(announcement, Is.Null);
        Assert.That(board.Select(3, "Feast", end + TimeSpan.FromMinutes(5), duration), Is.True);
    }

    [Test]
    public void CancellationSuppressesBroadcastAndEnforcesCooldown()
    {
        var board = new ServiceEventSchedule();
        var duration = TimeSpan.FromMinutes(45);
        Assert.That(board.Select(0, "Concert", TimeSpan.Zero, duration), Is.True);
        Assert.That(board.Select(1, "Concert", TimeSpan.FromMinutes(2), duration), Is.True);
        Assert.That(board.ActiveJob, Is.Null);
        Assert.That(board.Select(2, "Concert", TimeSpan.FromMinutes(3), duration), Is.False);
        Assert.That(board.Advance(TimeSpan.FromMinutes(7), out var announcement), Is.True);
        Assert.That(announcement, Is.Null);
        Assert.That(board.Advance(duration, out _), Is.False);
    }
}
