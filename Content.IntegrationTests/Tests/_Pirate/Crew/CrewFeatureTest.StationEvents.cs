// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Goobstation.Server.StationEvents.Components;
using Content.Server._Pirate.StationEvents;
using Content.Server._Pirate.StationEvents.Events;
using Content.Server.GameTicking;
using Content.Server.Ghost.Roles.Events;
using Content.Server.Mind;
using Content.Server.Psionics.Glimmer;
using Content.Server.Station.Components;
using Content.Server.Station.Systems;
using Content.Server.Storage.EntitySystems;
using Content.Shared._Pirate.CCVars;
using Content.Shared._Pirate.InvisiblePassenger;
using Content.Shared.Damage.Components;
using Content.Shared.EntityTable;
using Content.Shared.Ghost.Roles.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Psionics.Glimmer;
using Content.Shared.Station.Components;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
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
            foreach (var scheduler in new[] { "BlueshiftDirector", "SecretSalt" })
            {
                var director = server.ProtoMan.Index<EntityPrototype>(scheduler);
                Assert.That(director.TryGetComponent<SelectedGameRulesComponent>(out var selected,
                    server.EntMan.ComponentFactory), Is.True);
                var rules = tables.GetSpawns(selected!.ScheduledGameRules).Select(id => id.Id).ToArray();
                Assert.That(rules, Is.SupersetOf(common), scheduler);
                Assert.That(rules, Does.Not.Contain("GlimmerRandomAnimation"), scheduler);
                if (scheduler == "BlueshiftDirector")
                    Assert.That(rules, Does.Not.Contain("ButlerSpawn"), scheduler);
            }

            var calm = Draw("BasicGameRulesTableNoAntag");
            Assert.That(calm, Is.SupersetOf(common));
            Assert.That(calm, Does.Not.Contain("ButlerSpawn"));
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
        EntityUid rule = default;
        EntityUid toy = default;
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
            toy = em.SpawnAttachedTo("PlushieMoth", map.GridCoords);
            var loadedToy = em.SpawnAttachedTo("PlushieMoth", map.GridCoords);
            var hidden = em.SpawnAttachedTo("ExGrenade", map.GridCoords);
            var containers = server.System<SharedContainerSystem>();
            Assert.That(containers.Insert(hidden, containers.GetContainer(loadedToy, "stash")), Is.True);
            var pen = em.SpawnAttachedTo("Pen", map.GridCoords);
            var luggage = em.SpawnAttachedTo("MobDiscworldLuggage", map.GridCoords);
            var mouse = em.SpawnAttachedTo("MobMouse", map.GridCoords);
            var storage = server.System<EntityStorageSystem>();
            Assert.That(storage.CanInsert(mouse, luggage), Is.False);
            Assert.That(storage.Insert(pen, luggage), Is.True);

            var ticker = server.System<GameTicker>();
            Assert.That(ticker.StartGameRule("GlimmerRandomAnimation", out rule), Is.True);
            var selected = em.GetComponent<RandomAnimationRuleComponent>(rule).Animated.Select(a => a.Item).ToArray();
            Assert.That(selected, Does.Contain(cuffs));
            Assert.That(selected, Does.Contain(toy));
            Assert.That(selected, Does.Not.Contain(loadedToy));
            Assert.That(selected, Does.Not.Contain(grenade));
            Assert.That(selected, Does.Not.Contain(modular));
            Assert.That(selected, Does.Not.Contain(pen));
            Assert.That(em.GetComponent<GlimmerEventAffectedComponent>(rule).Entities, Is.EquivalentTo(selected));
            var user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(user, toy), Is.True);
        });
        await pair.RunTicksSync(2);
        await server.WaitAssertion(() =>
        {
            var animated = server.EntMan.GetComponent<RandomAnimationRuleComponent>(rule).Animated;
            Assert.That(animated.Select(a => a.Item), Does.Not.Contain(toy));
            server.System<GlimmerSystem>().SetGlimmer(500, "animated items test");
            Assert.That(server.System<GameTicker>().EndGameRule(rule), Is.True);
            Assert.That(server.System<GlimmerDisturbanceSystem>().TryGetDisturbance(toy, out var amount), Is.True);
            Assert.That(amount, Is.Negative);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AnimatedItemsRespectWallsAndTheirOwnHitCooldown()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        EntityUid toy = default, rule = default;
        DamageableComponent damage = default!;
        RandomAnimationRuleComponent.AnimatedItem item = default!;
        var nearPlayer = map.GridCoords.Offset(new Vector2(1.5f, 0.5f));
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var maps = server.System<SharedMapSystem>();
            for (var x = -1; x <= 5; x++)
            for (var y = -3; y <= 3; y++)
                maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);

            var station = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<StationDataComponent>(station);
            em.EnsureComponent<StationEventEligibleComponent>(station);
            server.System<StationSystem>().AddGridToStation(station, map.Grid.Owner);
            var target = em.SpawnAttachedTo("MobHuman", map.GridCoords.Offset(new Vector2(2.2f, 0.5f)));
            server.System<MindSystem>().ControlMob(pair.Player!.UserId, target);
            damage = em.GetComponent<DamageableComponent>(target);
            var wall = em.SpawnAttachedTo("WallSolid", nearPlayer);
            toy = em.SpawnAttachedTo("PlushieMoth", map.GridCoords.Offset(new Vector2(0.8f, 0.5f)));
            var ticker = server.System<GameTicker>();
            Assert.That(ticker.StartGameRule("GlimmerRandomAnimation", out rule), Is.True);
            var animation = em.GetComponent<RandomAnimationRuleComponent>(rule);
            item = animation.Animated.Single(a => a.Item == toy);
            var hitDamage = animation.HitDamage;
            Assert.That(hitDamage.DamageDict["Blunt"].Float(), Is.EqualTo(5f));
            Assert.That(animation.HitCooldown, Is.EqualTo(TimeSpan.FromSeconds(2)));

            Assert.That(ticker.StartGameRule("GlimmerRandomAnimation", out var secondRule), Is.True);
            var other = em.GetComponent<RandomAnimationRuleComponent>(secondRule);
            Assert.That(other.Animated.Select(a => a.Item), Does.Not.Contain(toy));
            ticker.EndGameRule(secondRule);

            // Check the wall before physics can push the two entities apart.
            server.System<RandomAnimationRule>().Update(0.15f);
            Assert.That(animation.NextMove, Is.GreaterThan(server.Timing.CurTime));
            Assert.That(damage.TotalDamage.Float(), Is.Zero);
            Assert.That(item.NextHit, Is.EqualTo(TimeSpan.Zero));
            em.DeleteEntity(wall);
            server.System<SharedTransformSystem>().SetCoordinates(toy, nearPlayer);
        });

        TimeSpan nextHit = default;
        var firstHit = 0f;
        await pair.RunSeconds(0.25f);
        await server.WaitAssertion(() =>
        {
            firstHit = damage.TotalDamage.Float();
            Assert.That(firstHit, Is.Positive);
            nextHit = item.NextHit;
            Assert.That(nextHit, Is.GreaterThan(server.Timing.CurTime));
        });

        await pair.RunSeconds(1.75f);
        await server.WaitAssertion(() =>
        {
            Assert.That(item.NextHit, Is.EqualTo(nextHit));
            server.System<SharedTransformSystem>().SetCoordinates(toy, nearPlayer);
        });
        await pair.RunSeconds(0.5f);
        await server.WaitAssertion(() =>
        {
            Assert.That(item.NextHit, Is.GreaterThan(nextHit));
            Assert.That(damage.TotalDamage.Float(), Is.GreaterThan(firstHit));
            server.System<GameTicker>().EndGameRule(rule);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("MobHuman", true)]
    [TestCase("MobPlasmaman", false)]
    public async Task CrewletOmenSkipsHostsThatIgniteWithoutProtectiveGear(string prototype, bool eligible)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            server.CfgMan.SetCVar(PirateVars.EventsDelayOverride, 0f);
            var station = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<StationDataComponent>(station);
            em.EnsureComponent<StationEventEligibleComponent>(station);
            server.System<StationSystem>().AddGridToStation(station, map.Grid.Owner);
            var host = em.SpawnAttachedTo(prototype, map.GridCoords);
            server.System<MindSystem>().ControlMob(pair.Player!.UserId, host);

            var ticker = server.System<GameTicker>();
            Assert.That(ticker.StartGameRule("CrewletOmen", out var rule), Is.True);
            var selected = em.GetComponent<CrewletOmenRuleComponent>(rule).Host;
            Assert.That(selected, Is.EqualTo(eligible ? host : (EntityUid?) null));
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
            var prototype = em.GetComponent<GhostRoleMobSpawnerComponent>(spawner).Prototype;
            Assert.That(prototype?.Id, Is.EqualTo("MobInvisible"));
            var passenger = em.SpawnAttachedTo(prototype, map.GridCoords);
            Assert.That(em.HasComponent<ArcaneInvisibilityComponent>(passenger), Is.False);
            em.EventBus.RaiseLocalEvent(passenger, new GhostRoleSpawnerUsedEvent(spawner, passenger), true);
            Assert.That(em.HasComponent<ArcaneInvisibilityComponent>(passenger), Is.True);
            var inventory = server.System<InventorySystem>();
            foreach (var slot in new[] { "jumpsuit", "shoes", "id", "ears" })
                Assert.That(inventory.TryGetSlotEntity(passenger, slot, out _), Is.True, slot);
        });
        await pair.CleanReturnAsync();
    }
}
