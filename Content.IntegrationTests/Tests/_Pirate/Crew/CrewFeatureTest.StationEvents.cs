// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server._Pirate.StationEvents.Events;
using Content.Server.GameTicking;
using Content.Server.Ghost.Roles.Events;
using Content.Server.Station.Components;
using Content.Server.Station.Systems;
using Content.Server.Storage.EntitySystems;
using Content.Shared._Pirate.InvisiblePassenger;
using Content.Shared.EntityTable;
using Content.Shared.Station.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Pirate.Crew;

public sealed partial class CrewFeatureTest
{
    [Test]
    public async Task StationEventsUseTheCorrectSchedulers()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var tables = server.System<EntityTableSystem>();
            string[] Draw(string table) => tables.GetSpawns(server.ProtoMan.Index<EntityTablePrototype>(table))
                .Select(id => id.Id).ToArray();

            var common = new[]
            {
                "CargoCategorySurgeEvent", "CentComRandomEvent", "CrewletOmen", "InvisibleSpawn",
                "LawBreakerVirus", "LightOverloadRuleBlinking", "LuggageMigration", "NightShift",
                "Polybius", "SecurityDrill", "UtilityLineRupture", "VendorMalfunction",
                "WireCutVendingMachine", "WormholesSpawn",
            };
            foreach (var table in new[] { "BlueshiftEventsTable", "BasicGameRulesTableNoAntag" })
            {
                var rules = Draw(table);
                Assert.That(rules, Is.SupersetOf(common), table);
                Assert.That(rules, Does.Not.Contain("ButlerSpawn"), table);
                Assert.That(rules, Does.Not.Contain("GlimmerRandomAnimation"), table);
            }

            Assert.That(Draw("BasicAntagEventsTable"), Does.Contain("ButlerSpawn"));
            Assert.That(Draw("UnknownShuttlesFriendlyTable"), Does.Contain("UnknownShuttleSkeletonMafia"));
            Assert.That(Draw("GlimmerEventsTable"), Does.Contain("GlimmerRandomAnimation"));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AnimatedItemsExcludeGrenadesAndHeldObjects()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var station = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<StationDataComponent>(station);
            em.EnsureComponent<StationEventEligibleComponent>(station);
            server.System<StationSystem>().AddGridToStation(station, map.Grid.Owner);
            var cuffs = em.SpawnAttachedTo("Handcuffs", map.GridCoords);
            var grenade = em.SpawnAttachedTo("ExGrenade", map.GridCoords);
            var modular = em.SpawnAttachedTo("ModularGrenade", map.GridCoords);
            var pen = em.SpawnAttachedTo("Pen", map.GridCoords);
            var luggage = em.SpawnAttachedTo("MobDiscworldLuggage", map.GridCoords);
            var mouse = em.SpawnAttachedTo("MobMouse", map.GridCoords);
            var storage = server.System<EntityStorageSystem>();
            Assert.That(storage.CanInsert(mouse, luggage), Is.False);
            Assert.That(storage.Insert(pen, luggage), Is.True);

            var ticker = server.System<GameTicker>();
            Assert.That(ticker.StartGameRule("GlimmerRandomAnimation", out var rule), Is.True);
            var selected = em.GetComponent<RandomAnimationRuleComponent>(rule).Animated.Select(a => a.Item).ToArray();
            Assert.That(selected, Does.Contain(cuffs));
            Assert.That(selected, Does.Not.Contain(grenade));
            Assert.That(selected, Does.Not.Contain(modular));
            Assert.That(selected, Does.Not.Contain(pen));
            ticker.EndGameRule(rule);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PassengerGetsInvisibilityWhenGhostTakesRole()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var spawner = em.SpawnAttachedTo("InvisibleSpawner", map.GridCoords);
            var passenger = em.SpawnAttachedTo("MobInvisible", map.GridCoords);
            Assert.That(em.HasComponent<ArcaneInvisibilityComponent>(passenger), Is.False);
            em.EventBus.RaiseLocalEvent(passenger, new GhostRoleSpawnerUsedEvent(spawner, passenger), true);
            Assert.That(em.HasComponent<ArcaneInvisibilityComponent>(passenger), Is.True);
        });
        await pair.CleanReturnAsync();
    }
}
