// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using Content.Client.Lathe.UI;
using NUnit.Framework;

namespace Content.Tests._Pirate.CrewQuality;

[TestFixture]
public sealed class PrintProgressTest
{
    [TestCase(-1, 10, 0f)]
    [TestCase(5, 10, 0.5f)]
    [TestCase(11, 10, 1f)]
    [TestCase(0, 0, 0f)]
    public void HandlesReopeningAndInstantPrints(int seconds, int duration, float fraction)
    {
        Assert.That(LatheMenu.PrintFraction(TimeSpan.FromSeconds(seconds), TimeSpan.FromSeconds(duration)),
            Is.EqualTo(fraction));
    }
}
