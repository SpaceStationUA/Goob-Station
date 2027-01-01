// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Server._Pirate.ArenaConsole;
using Content.Shared._Pirate.ArenaConsole;
using Content.Shared._Pirate.ArenaConsole.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class ArenaHordeSeparationTest
{
    [TestCase(MobState.Dead, 1, true)]
    [TestCase(MobState.Critical, 0, true)]
    [TestCase(MobState.Critical, 1, false)]
    public async Task DeletingLastLivingAvatarChecksForSelfRevivalBeforeVictory(MobState state, int revivals, bool defeated)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        await server.WaitAssertion(() =>
        {
            var console = em.SpawnEntity(null, map.GridCoords);
            var session = em.EnsureComponent<ADTArenaSessionComponent>(console);
            session.Game = "ADTArenaGameHorde";
            var rule = em.EnsureComponent<ADTArenaHordeRuleComponent>(console);
            rule.StartedAt = server.Timing.CurTime;
            rule.WavesRunning = true;

            EntityUid AddAvatar(ADTArenaTeam team)
            {
                var uid = em.SpawnEntity("ADTArenaHordeSurvivor", map.GridCoords);
                var avatar = em.EnsureComponent<ADTArenaAvatarComponent>(uid);
                avatar.Console = console;
                avatar.Team = team;
                em.EnsureComponent<ADTArenaHordeSurvivorComponent>(uid).Console = console;
                session.Avatars.Add(team, uid);
                return uid;
            }

            var teammate = AddAvatar(ADTArenaTeam.Blue);
            var lastAlive = AddAvatar(ADTArenaTeam.Red);
            var survivor = em.GetComponent<ADTArenaHordeSurvivorComponent>(teammate);
            survivor.Revivals = revivals;
            server.System<MobStateSystem>().ChangeMobState(teammate, state);
            Assert.That(rule.Finished, Is.False);

            em.DeleteEntity(lastAlive);
            Assert.That(session.Avatars.Count, Is.EqualTo(1));
            if (defeated)
                rule.Duration = 0f; // Timer expires on the same tick.
            server.System<ADTArenaHordeSystem>().Update(0.05f);

            Assert.That(rule.Finished, Is.EqualTo(defeated));
            if (defeated)
                Assert.That(session.Banner, Is.EqualTo(Loc.GetString("adt-arena-banner-horde-defeat", ("time", "00:00"))));
            else
                Assert.That(survivor.ReviveProgress, Is.GreaterThan(0f));
        });
        await pair.CleanReturnAsync();
    }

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
        CheckSeparation(enemies);
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(63)]
    [TestCase(64)]
    [TestCase(65)]
    [TestCase(129)]
    [TestCase(310)]
    public void WavesMatchOrderedNeighboursAcrossBlocks(int count)
    {
        var enemies = new (int Id, Vector2 Position, float Radius)[count];
        for (var i = 0; i < count; i++)
        {
            // Overlapping groups straddle cell and block boundaries. Distant groups share bins.
            var position = new Vector2((i % 5 - 2) * 0.19f, (i % 11 - 5) * 0.11f);
            if (i % 9 == 0)
                position.X += 64f;
            if (i % 8 == 0)
                position = Vector2.Zero;

            enemies[i] = (i + 1, position, i % 31 == 0 ? 1.7f : 0.2f + (i % 4) * 0.1f);
        }

        CheckSeparation(enemies);
    }

    private static void CheckSeparation((int Id, Vector2 Position, float Radius)[] enemies)
    {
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
