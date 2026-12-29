// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Server._Pirate.ArenaConsole;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class ArenaHordeSeparationTest
{
    [Test]
    public void PairwisePushMatchesOrderedNeighbours()
    {
        (int Id, Vector2 Position, float Radius)[] enemies =
        [
            (2, Vector2.Zero, 0.2f),
            (5, new Vector2(-0.21f, 0.13f), 0.3f),
            (8, Vector2.Zero, 0.25f),
            (3, new Vector2(0.002f, 0f), 0.2f),
            (4, new Vector2(0.24f, -0.25f), 0.8f),
            (7, new Vector2(-0.06f, 0.31f), 0.35f),
            (9, new Vector2(4f, 2f), 0.4f)
        ];
        var points = Array.ConvertAll(enemies,
            e => new ADTArenaHordeSystem.SeparationPoint(e.Position, e.Radius, e.Id));
        ADTArenaHordeSystem.CalculateSeparation(points);

        // Reference the original per-enemy sum, including coincident enemies with equal ID parity.
        for (var i = 0; i < enemies.Length; i++)
        {
            var enemy = enemies[i];
            var push = Vector2.Zero;
            foreach (var other in enemies)
            {
                if (other.Id == enemy.Id)
                    continue;
                var offset = enemy.Position - other.Position;
                var spacing = (enemy.Radius + other.Radius) * 0.9f;
                var squared = offset.LengthSquared();
                if (squared >= spacing * spacing)
                    continue;
                var distance = MathF.Sqrt(squared);
                push += squared < 0.0001f
                    ? new Vector2(enemy.Id % 2 == 0 ? 1f : -1f, 0f)
                    : offset / distance * (1f - distance / spacing);
            }

            Assert.That(points[i].Push, Is.EqualTo(push), $"Enemy {enemy.Id}");
        }
    }
}
