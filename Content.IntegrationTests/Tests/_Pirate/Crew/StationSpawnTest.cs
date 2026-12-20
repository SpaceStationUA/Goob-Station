// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server.GameTicking;
using Content.Server.Spawners.Components;
using Content.Server.Station.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Pirate.Crew;

[TestFixture]
public sealed class StationSpawnTest
{
    [Test]
    public async Task LateJoinFallbackStaysOnSelectedStation()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { DummyTicker = false, Dirty = true });
        var server = pair.Server;
        var arena = await pair.CreateTestMap();
        var deck = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var ticker = server.System<GameTicker>();
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
            var station = ticker.GetSpawnableStations().Single();
            var stations = server.System<StationSystem>();
            var spawning = server.System<StationSpawningSystem>();
            foreach (var (uid, _) in em.AllComponentsList<SpawnPointComponent>())
            {
                if (stations.GetOwningStation(uid) == station)
                    em.DeleteEntity(uid);
            }

            // Thunderdome uses the same late-join markers as normal stations.
            em.SpawnAttachedTo("SpawnPointLatejoin", arena.GridCoords);
            stations.AddGridToStation(station, deck.Grid.Owner);
            var arrivals = new EntityCoordinates(deck.Grid, 0.5f, 0.5f);
            var security = new EntityCoordinates(deck.Grid, 1.5f, 0.5f);
            var passenger = new EntityCoordinates(deck.Grid, 2.5f, 0.5f);
            var maps = server.System<SharedMapSystem>();
            maps.SetTile(deck.Grid.Owner, deck.Grid.Comp, security, deck.Tile.Tile);
            maps.SetTile(deck.Grid.Owner, deck.Grid.Comp, passenger, deck.Tile.Tile);
            em.SpawnAttachedTo("SpawnPointObserver", arrivals);
            em.SpawnAttachedTo("SpawnPointCaptain", arrivals);

            EntityUid? SpawnOfficer() => spawning.SpawnPlayerCharacterOnStation(station, "SecurityOfficer", null);

            Assert.That(SpawnOfficer(), Is.Null);
            em.SpawnAttachedTo("SpawnPointPassenger", passenger);
            Assert.That(server.Transform(SpawnOfficer()!.Value).Coordinates, Is.EqualTo(passenger));
            em.SpawnAttachedTo("SpawnPointSecurityOfficer", security);
            Assert.That(server.Transform(SpawnOfficer()!.Value).Coordinates, Is.EqualTo(security));
            em.SpawnAttachedTo("SpawnPointLatejoin", arrivals);
            Assert.That(server.Transform(SpawnOfficer()!.Value).Coordinates, Is.EqualTo(arrivals));
        });
        await pair.CleanReturnAsync();
    }
}
