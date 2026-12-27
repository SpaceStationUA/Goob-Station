// SPDX-FileCopyrightText: 2024-2026 Starlight
// SPDX-License-Identifier: MIT
// Adapted from ss14Starlight/space-station-14 #5700 (launch and impact tests).

using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server._Pirate.Salvage.Ruins;
using Content.Server._Pirate.StationEvents.Events;
using Content.Server.GameTicking;
using Content.Server.Shuttles.Components;
using Content.Server.Station.Components;
using Content.Server.Station.Systems;
using Content.Shared.EntityTable;
using Content.Shared.Friction;
using Content.Shared.Station.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class WreckSwarmTest
{
    [Test]
    public void WreckCorridorFollowsFlightPath()
    {
        var spawn = new Vector2(12f, -8f);
        var target = spawn + new Vector2(60f, 80f);
        var corridor = WreckSwarmSystem.BuildCorridor(spawn, target, 3f);
        var midpoint = (spawn + target) / 2f;

        Assert.That(Vector2.Distance(corridor.Center, midpoint), Is.LessThan(0.001f));
        Assert.That(corridor.Contains(Vector2.Lerp(spawn, target, 0.95f)), Is.True);
        Assert.That(corridor.Contains(midpoint + new Vector2(-8f, 6f)), Is.False);
    }

    [Test]
    public async Task ScheduledWreckLaunchesTowardStationAndCleansTemporaryMap()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap(true, "FloorSteel");
        var server = pair.Server;
        var initialMapCount = 0;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var tables = server.System<EntityTableSystem>();
            foreach (var name in new[] { "BasicMeteorSwarmEventsTable", "GameDirectorRulesTable", "BlueshiftEventsTable" })
            {
                var ids = tables.GetSpawns(server.ProtoMan.Index<EntityTablePrototype>(name)).Select(id => id.Id);
                Assert.That(ids.Count(id => id.Contains("WreckSwarm")), Is.EqualTo(3), name);
            }

            server.System<SharedMapSystem>().SetTiles(map.Grid.Owner, map.Grid.Comp, Square(map.Tile.Tile));
            var station = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<StationDataComponent>(station);
            em.EnsureComponent<StationEventEligibleComponent>(station);
            server.System<StationSystem>().AddGridToStation(station, map.Grid.Owner);
            initialMapCount = em.Count<MapComponent>();
            server.ResolveDependency<IRobustRandom>().SetSeed(534);
            Assert.That(server.System<GameTicker>().StartGameRule("GameRuleSmallWreckSwarmSpawn", out _), Is.True);
        });

        await server.WaitRunTicks(5);
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            Assert.That(em.Count<MapComponent>(), Is.EqualTo(initialMapCount));
            var grids = em.AllEntityQueryEnumerator<MapGridComponent, TransformComponent>();
            var launched = 0;
            while (grids.MoveNext(out var uid, out var grid, out var xform))
            {
                if (xform.MapID != map.MapId || uid == map.Grid.Owner || uid == map.MapUid)
                    continue;

                launched++;
                var body = em.GetComponent<PhysicsComponent>(uid);
                Assert.That(em.HasComponent<ShuttleComponent>(uid), Is.False);
                Assert.That(body.BodyType, Is.EqualTo(BodyType.Dynamic));
                Assert.That(grid.LocalAABB.Width, Is.Positive);
                Assert.That(Vector2.Dot(body.LinearVelocity, map.Grid.Comp.LocalAABB.Center - xform.LocalPosition), Is.Positive);
            }

            Assert.That(launched, Is.Positive);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task MovingWreckDamagesStationThroughSingleShuttleImpact()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap(true, "FloorSteel");
        var server = pair.Server;
        var initialTiles = 0;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var maps = server.System<SharedMapSystem>();
            var physics = server.System<SharedPhysicsSystem>();
            var tiles = Square(map.Tile.Tile);
            maps.SetTiles(map.Grid.Owner, map.Grid.Comp, tiles);
            initialTiles = maps.GetAllTiles(map.Grid.Owner, map.Grid.Comp).Count();
            Assert.That(em.HasComponent<ShuttleComponent>(map.Grid.Owner), Is.True);
            physics.SetBodyType(map.Grid.Owner, BodyType.Static, body: em.GetComponent<PhysicsComponent>(map.Grid.Owner));

            var ruin = new RuinGeneratorSystem.RuinResult { FloorTiles = tiles };
            var wreck = server.System<RuinGeneratorSystem>().SpawnRuinGrid(map.MapId, ruin, 1)!.Value;
            var body = em.GetComponent<PhysicsComponent>(wreck);
            Assert.That(em.HasComponent<ShuttleComponent>(wreck), Is.False);
            Assert.That(em.GetComponent<TileFrictionModifierComponent>(wreck).Modifier, Is.EqualTo(0.5f));
            server.System<SharedTransformSystem>().SetWorldPosition(wreck, new Vector2(-10.05f, 0f));
            physics.SetLinearVelocity(wreck, new Vector2(50f, 0f), body: body);
        });

        await server.WaitRunTicks(120);
        await server.WaitAssertion(() =>
        {
            Assert.That(server.EntMan.EntityExists(map.Grid.Owner), Is.True);
            var tiles = server.System<SharedMapSystem>().GetAllTiles(map.Grid.Owner, map.Grid.Comp);
            Assert.That(tiles.Count(), Is.LessThan(initialTiles));
        });
        await pair.CleanReturnAsync();
    }

    private static List<(Vector2i Position, Tile Tile)> Square(Tile tile)
    {
        var tiles = new List<(Vector2i, Tile)>();
        for (var x = 0; x < 10; x++)
        for (var y = 0; y < 10; y++)
            tiles.Add((new Vector2i(x, y), tile));
        return tiles;
    }
}
