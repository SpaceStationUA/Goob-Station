// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Server._Pirate.MeteorShield;
using Content.Server._Pirate.StationGoals;
using Content.Server.Cargo.Components;
using Content.Server.Station.Systems;
using Content.Shared._Pirate.MeteorShield;
using Content.Shared.Station.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class MeteorShieldTest
{
    [Test]
    public async Task SatellitesNeedSpaceLineOfSightAndRange()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var shield = server.System<MeteorShieldSystem>();
            var station = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<StationDataComponent>(station);
            server.System<StationSystem>().AddGridToStation(station, map.Grid.Owner);
            var aboard = em.SpawnAttachedTo("MeteorShieldSatellite", map.GridCoords.Offset(new Vector2(0.5f)));
            Assert.That(shield.TryToggle(aboard, null), Is.False);
            em.DeleteEntity(aboard);
            em.SpawnAttachedTo("WallSolid", map.GridCoords.Offset(new Vector2(0.5f)));

            EntityUid InSpace(string id, float x) =>
                em.SpawnAttachedTo(id, new EntityCoordinates(map.MapUid, x, 0.5f));

            var satellite = InSpace("MeteorShieldSatellite", 4f);
            Assert.That(shield.TryToggle(satellite, null), Is.True);
            var near = InSpace("MeteorSmall", 8f);
            var far = InSpace("MeteorSmall", 25f);
            var behindWall = InSpace("MeteorSmall", -3f);

            shield.Update(0f);
            Assert.That(em.IsQueuedForDeletion(near), Is.True);
            Assert.That(em.IsQueuedForDeletion(far), Is.False);
            Assert.That(em.IsQueuedForDeletion(behindWall), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OnlyMainDeckCoverageCanCompleteTheGoalAndCloseTheMarket()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var other = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        var goals = server.System<StationGoalSystem>();
        var shield = server.System<MeteorShieldSystem>();
        EntityUid station = default;
        await server.WaitAssertion(() =>
        {
            server.System<SharedMapSystem>().SetTile(map.Grid.Owner, map.Grid.Comp,
                map.GridCoords.Offset(new Vector2(1, 0)), map.Tile.Tile);
            station = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<StationDataComponent>(station);
            var stationSystem = server.System<StationSystem>();
            stationSystem.AddGridToStation(station, map.Grid.Owner);
            stationSystem.AddGridToStation(station, other.Grid.Owner);

            var db = em.EnsureComponent<StationCargoOrderDatabaseComponent>(station);
            var objectives = em.EnsureComponent<StationGoalsComponent>(station);
            Assert.That(db.Markets.Contains("StationGoalMeteorShield"), Is.False);
            Assert.That(goals.TryActivate((station, objectives), "MeteorShield", true), Is.True);
            Assert.That(db.Markets.Contains("StationGoalMeteorShield"), Is.True);

            var satellite = em.SpawnAttachedTo("MeteorShieldSatellite", new EntityCoordinates(other.MapUid, 4, 0));
            Assert.That(shield.TryToggle(satellite, null), Is.True);
        });

        await server.WaitRunTicks(350);
        await server.WaitAssertion(() =>
        {
            Assert.That(goals.TryGetActiveTarget(station, MeteorShieldSystem.CoverageKey, out var target), Is.True);
            Assert.That(target, Is.EqualTo(70f));
            var satellite = em.SpawnAttachedTo("MeteorShieldSatellite", new EntityCoordinates(map.MapUid, 4, 0));
            Assert.That(shield.TryToggle(satellite, null), Is.True);
        });

        await server.WaitRunTicks(350);
        await server.WaitAssertion(() =>
        {
            Assert.That(goals.TryGetActiveTarget(station, MeteorShieldSystem.CoverageKey, out _), Is.False);
            Assert.That(em.GetComponent<StationCargoOrderDatabaseComponent>(station).Markets.Contains("StationGoalMeteorShield"), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
