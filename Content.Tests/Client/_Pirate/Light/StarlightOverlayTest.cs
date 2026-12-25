// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client._Pirate.Light;
using NUnit.Framework;
using Robust.Shared.Maths;

namespace Content.Tests.Client._Pirate.Light;

[TestFixture]
public sealed class StarlightOverlayTest
{
    [Test]
    public void SolidColumnUsesOneGridLocalRectangle()
    {
        var run = new StarlightOverlay.OpaqueTileRun(2);
        for (var y = -2; y < 3; y++)
            Assert.That(run.Append(new Vector2i(-1, y), true), Is.Null);

        Assert.That(run.Flush(), Is.EqualTo(new Box2(-2, -4, 0, 6)));
        Assert.That(run.Flush(), Is.Null);
    }

    [Test]
    public void OpeningsSkippedTilesAndNewColumnsEndThePreviousRun()
    {
        var run = new StarlightOverlay.OpaqueTileRun(1);
        Assert.That(run.Append(new Vector2i(0, 0), true), Is.Null);
        Assert.That(run.Append(new Vector2i(0, 1), false), Is.EqualTo(new Box2(0, 0, 1, 1)));
        Assert.That(run.Append(new Vector2i(0, 2), true), Is.Null);
        Assert.That(run.Append(new Vector2i(0, 4), true), Is.EqualTo(new Box2(0, 2, 1, 3)));
        Assert.That(run.Append(new Vector2i(1, 5), true), Is.EqualTo(new Box2(0, 4, 1, 5)));
        Assert.That(run.Flush(), Is.EqualTo(new Box2(1, 5, 2, 6)));
    }
}
