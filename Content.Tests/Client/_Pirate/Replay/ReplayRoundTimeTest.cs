// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using Content.Client._Pirate.Replay;
using NUnit.Framework;

namespace Content.Tests.Client._Pirate.Replay;

[TestFixture]
public sealed class ReplayRoundTimeTest
{
    [TestCase("0", 0d)]
    [TestCase("45", 45d)]
    [TestCase("23:45", 1425d)]
    [TestCase("1:23:45", 5025d)]
    [TestCase("02:03.5", 123.5d)]
    [TestCase("24:01:02", 86462d)]
    public void ParsesSecondsMinutesAndHours(string text, double seconds)
    {
        Assert.That(ReplayObserverSystem.TryParseRoundTime(text, out var time), Is.True);
        Assert.That(time, Is.EqualTo(TimeSpan.FromSeconds(seconds)));
    }

    [TestCase("")]
    [TestCase("-1")]
    [TestCase("NaN")]
    [TestCase("Infinity")]
    [TestCase("1::30")]
    [TestCase("1:-2:30")]
    [TestCase("1:2:3:4")]
    [TestCase("8640001")]
    [TestCase("1e999")]
    public void InvalidTimeDoesNotSeek(string text)
    {
        Assert.That(ReplayObserverSystem.TryParseRoundTime(text, out _), Is.False);
    }

    [TestCase(45, 0, 45)]
    [TestCase(45, 30, 15)]
    [TestCase(10, 30, 0)]
    [TestCase(0, -15, 15)]
    [TestCase(10, -15, 25)]
    [TestCase(60, -15, 60)]
    public void SeekRespectsLobbyLateStartAndRecordingBounds(int roundTime, int offset, int expected)
    {
        var position = ReplayObserverSystem.ReplayPosition(
            TimeSpan.FromSeconds(roundTime),
            TimeSpan.FromSeconds(offset),
            TimeSpan.FromSeconds(60));

        Assert.That(position, Is.EqualTo(TimeSpan.FromSeconds(expected)));
    }

    [TestCase(0L, 0, 0)]
    [TestCase(449999550L, 1, 1)]
    [TestCase(450000000L, 1, 2)]
    [TestCase(500000000L, 2, 2)]
    public void SeekDoesNotRoundDownToThePreviousSecond(long ticks, int engineIndex, int expectedIndex)
    {
        TimeSpan[] times = [TimeSpan.Zero, TimeSpan.FromTicks(449999550), TimeSpan.FromTicks(450332883)];
        Assert.That(ReplayObserverSystem.FirstTickAtOrAfter(times, engineIndex, TimeSpan.FromTicks(ticks)), Is.EqualTo(expectedIndex));
    }

    [TestCase(-61, "-00:01:01")]
    [TestCase(0, "00:00:00")]
    [TestCase(86462, "24:01:02")]
    public void ClockShowsLobbyAndDays(int seconds, string expected)
    {
        Assert.That(ReplayObserverSystem.FormatRoundTime(TimeSpan.FromSeconds(seconds)), Is.EqualTo(expected));
    }
}
