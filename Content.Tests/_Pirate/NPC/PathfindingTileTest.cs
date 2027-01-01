// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.NPC.Pathfinding;
using Content.Shared.NPC;
using NUnit.Framework;
using Robust.Shared.Maths;

namespace Content.Tests._Pirate.NPC;

[TestFixture]
public sealed class PathfindingTileTest
{
    private const int Size = SharedPathfindingSystem.SubStep;

    [Test]
    public void AlignsOnlyAdjacentRunsInFirstSeenOrder()
    {
        var samples = new PathfindingData[Size * Size];
        var boxes = new Box2i[samples.Length];
        var door = new PathfindingData(PathfindingBreadcrumbFlag.Door, 1, 2, 10f);
        samples[0] = samples[Size] = samples[3 * Size] = door;

        var count = PathfindingSystem.BuildTileBoxes(samples, boxes);

        Assert.That(boxes[..count], Is.EqualTo(new[]
        {
            new Box2i(0, 0, 1, 0),
            new Box2i(0, 1, 1, 3),
            new Box2i(2, 0, 2, 3),
            new Box2i(3, 0, 3, 0),
            new Box2i(3, 1, 3, 3),
        }));
    }

    [Test]
    public void RunsWithTheSameBottomButDifferentHeightsStaySeparate()
    {
        var samples = new PathfindingData[Size * Size];
        var boxes = new Box2i[samples.Length];
        for (var x = 0; x < Size; x++)
        {
            var split = x is 1 or 2 ? 3 : 2;
            for (var y = split; y < Size; y++)
                samples[x * Size + y].CollisionMask = 1;
        }

        var count = PathfindingSystem.BuildTileBoxes(samples, boxes);

        Assert.That(boxes[..count], Is.EqualTo(new[]
        {
            new Box2i(0, 0, 0, 1),
            new Box2i(0, 2, 0, 3),
            new Box2i(1, 0, 2, 2),
            new Box2i(1, 3, 2, 3),
            new Box2i(3, 0, 3, 1),
            new Box2i(3, 2, 3, 3),
        }));
    }

    [Test]
    public void DamageAloneSeparatesRunsAndAllSamplesCanDiffer()
    {
        var samples = new PathfindingData[Size * Size];
        var boxes = new Box2i[samples.Length];
        Assert.That(PathfindingSystem.BuildTileBoxes(samples, boxes), Is.EqualTo(1));
        Assert.That(boxes[0], Is.EqualTo(new Box2i(0, 0, Size - 1, Size - 1)));

        for (var i = 0; i < samples.Length; i++)
            samples[i].Damage = (i / Size + i % Size) % 2;

        Assert.That(PathfindingSystem.BuildTileBoxes(samples, boxes), Is.EqualTo(samples.Length));
        for (var i = 0; i < samples.Length; i++)
        {
            var x = i / Size;
            var y = i % Size;
            Assert.That(boxes[i], Is.EqualTo(new Box2i(x, y, x, y)));
        }
    }
}
