// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Server._Pirate.Cargo;
using Content.Server._Pirate.MeteorShield;
using Content.Server._Pirate.StationGoals;
using Content.Server.Cargo.Components;
using Content.Server.Cargo.Systems;
using Content.Server.Station.Systems;
using Content.Shared._Pirate.MeteorShield;
using Content.Shared.Station.Components;
using Content.Shared.Cargo;
using Content.Shared.Storage.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class MeteorShieldTest
{
    [Test]
    public async Task AllThreePurchasedSatellitesBelongToTheOrderingStation()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var station = em.SpawnAttachedTo(null, map.GridCoords);
            var crate = em.SpawnAttachedTo("CrateMeteorShieldSatellites", map.GridCoords);
            var order = new CargoOrderData(1, "CrateMeteorShieldSatellites", "shield", 3000, 1, "User", "", "Engineering", 0);
            var delivery = new CargoDeliveryEvent(station, order, true);
            em.EventBus.RaiseLocalEvent(crate, ref delivery);
            var contents = em.GetComponent<EntityStorageComponent>(crate).Contents.ContainedEntities;
            Assert.That(contents.Count, Is.EqualTo(3));
            foreach (var item in contents)
                Assert.That(em.GetComponent<MeteorShieldSatelliteComponent>(item).PurchasedBy, Is.EqualTo(station));
        });
        await pair.CleanReturnAsync();
    }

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
        var cargo = server.System<CargoSystem>();
        var cargoBefore = 0;
        var engineeringBefore = 0;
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

            // Copy the real station reward mapping without spawning shuttles or unrelated services.
            var components = server.ProtoMan.Index<EntityPrototype>("StandardNanotrasenStation").Components;
            em.AddComponents(station, new ComponentRegistry
            {
                ["StationBankAccount"] = components["StationBankAccount"],
                ["StationCargoOrderDatabase"] = components["StationCargoOrderDatabase"],
                ["StationGoals"] = components["StationGoals"],
            });
            var db = em.GetComponent<StationCargoOrderDatabaseComponent>(station);
            var objectives = em.GetComponent<StationGoalsComponent>(station);
            cargoBefore = cargo.GetBalanceFromAccount(station, "Cargo");
            engineeringBefore = cargo.GetBalanceFromAccount(station, "Engineering");
            Assert.That(db.Markets.Contains("StationGoalMeteorShield"), Is.False);
            Assert.That(goals.TryActivate((station, objectives), "MeteorShield", true), Is.True);
            Assert.That(db.Markets.Contains("StationGoalMeteorShield"), Is.True);

            var satellite = em.SpawnAttachedTo("MeteorShieldSatellite", new EntityCoordinates(other.MapUid, 4, 0));
            Assert.That(shield.TryToggle(satellite, null), Is.True);
        });

        await server.WaitRunTicks(server.Timing.TickRate * 6);
        await server.WaitAssertion(() =>
        {
            Assert.That(goals.TryGetActiveTarget(station, MeteorShieldSystem.CoverageKey, out var target), Is.True);
            Assert.That(target, Is.EqualTo(70f));
            var satellite = em.SpawnAttachedTo("MeteorShieldSatellite", new EntityCoordinates(map.MapUid, 4, 0));
            Assert.That(shield.TryToggle(satellite, null), Is.True);
        });

        await server.WaitRunTicks(server.Timing.TickRate * 6);
        await server.WaitAssertion(() =>
        {
            Assert.That(goals.TryGetActiveTarget(station, MeteorShieldSystem.CoverageKey, out _), Is.False);
            Assert.That(em.GetComponent<StationCargoOrderDatabaseComponent>(station).Markets.Contains("StationGoalMeteorShield"), Is.False);
            goals.ReportProgress(station, MeteorShieldSystem.CoverageKey, 100);
            Assert.That(cargo.GetBalanceFromAccount(station, "Cargo"), Is.EqualTo(cargoBefore + 12500));
            Assert.That(cargo.GetBalanceFromAccount(station, "Engineering"), Is.EqualTo(engineeringBefore + 12500));
        });
        await pair.CleanReturnAsync();
    }
}
