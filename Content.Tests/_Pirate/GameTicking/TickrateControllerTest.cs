// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using Content.Server._Pirate.GameTicking;
using NUnit.Framework;

namespace Content.Tests._Pirate.GameTicking;

[TestFixture]
public sealed class TickrateControllerTest
{
    private TickrateController _controller;
    private TimeSpan _now;

    [SetUp]
    public void SetUp()
    {
        _controller = default;
        _now = TimeSpan.Zero;
        _controller.Observe(_now, TimeSpan.Zero, 1, 30, 20, 45);
    }

    private int Window(int tickMs, int ticks = 90, int rate = 30, int min = 20, int max = 45)
    {
        _now += TimeSpan.FromSeconds(3);
        return _controller.Observe(_now, TimeSpan.FromMilliseconds(tickMs * ticks), ticks, rate, min, max);
    }

    [TestCase(31, 90)] // Little spare time even though the server still keeps up.
    [TestCase(12, 75)] // Lost wall time outside of simulation.
    public void OnlySustainedOverloadReducesRate(int tickMs, int ticks)
    {
        Assert.That(Window(tickMs, ticks), Is.EqualTo(30));
        Assert.That(Window(25), Is.EqualTo(30));
        Assert.That(Window(tickMs, ticks), Is.EqualTo(30));
        Assert.That(Window(tickMs, ticks), Is.EqualTo(25));
    }

    [Test]
    public void RecoveryNeedsContinuousHeadroomAtTheHigherRate()
    {
        for (var i = 0; i < 9; i++)
            Assert.That(Window(20), Is.EqualTo(30));

        // 75% at 30 TPS but 87.5% at 35 TPS.
        Assert.That(Window(25), Is.EqualTo(30));
        for (var i = 0; i < 9; i++)
            Assert.That(Window(20), Is.EqualTo(30));

        Assert.That(Window(20), Is.EqualTo(35));
    }

    [Test]
    public void RecoveryRequiresCatchingUpAcrossWindows()
    {
        // 28.67 TPS is inside the hold band for 30 TPS, but cannot sustain an increase.
        for (var i = 0; i < 10; i++)
            Assert.That(Window(12, 86), Is.EqualTo(30));

        for (var i = 0; i < 9; i++)
            Assert.That(Window(12, i % 2 == 0 ? 89 : 91), Is.EqualTo(30));

        Assert.That(Window(12, 91), Is.EqualTo(35));
    }

    [Test]
    public void RecoveryStopsAtCustomCeiling()
    {
        Assert.That(Window(15, max: 32), Is.EqualTo(30));
        for (var i = 0; i < 9; i++)
            Assert.That(Window(15, max: 32), Is.EqualTo(30));

        Assert.That(Window(15, max: 32), Is.EqualTo(32));
    }

    [Test]
    public void CountsAllCatchUpTicksAndExcludesIdleTime()
    {
        for (var i = 1; i <= 300; i++)
        {
            var now = TimeSpan.FromMilliseconds(100 * i);
            var target = _controller.Observe(now, TimeSpan.FromMilliseconds(60), 3, 30, 20, 45);
            Assert.That(target, Is.EqualTo(i < 300 ? 30 : 35));
        }
    }

    [Test]
    public void ManualChangesDiscardOldMeasurementsAndRespectCustomLimits()
    {
        Assert.That(Window(32), Is.EqualTo(30));
        Assert.That(Window(32, rate: 28, min: 26), Is.EqualTo(28));
        Assert.That(Window(34, 84, 28, 26), Is.EqualTo(28));
        Assert.That(Window(34, 84, 28, 26), Is.EqualTo(26));
    }

    [TestCase(15, 20, 45, 20)]
    [TestCase(55, 20, 45, 45)]
    [TestCase(30, 35, 35, 35)]
    [TestCase(30, 50, 25, 25)]
    [TestCase(30, -1, 0, 10)]
    [TestCase(30, 500, 700, 120)]
    public void BoundsApplyImmediately(int rate, int min, int max, int expected)
    {
        Assert.That(Window(15, rate: rate, min: min, max: max), Is.EqualTo(expected));
    }
}
