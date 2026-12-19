// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Globalization;
using System.Numerics;
using Content.Goobstation.Server.MisandryBox.Thunderdome;
using Content.Pirate.Server.Thunderdome;
using Content.Server.Spawners.Components;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.Components;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using System.Linq;
using Content.Goobstation.Shared.MisandryBox.Thunderdome;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Station;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class ThunderdomeLoadoutTest
{
    [Test]
    public async Task NewLoadoutsEquipTheirAdvertisedWeaponsOverBaseGear()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var rule = em.GetComponent<ThunderdomeRuleComponent>(em.SpawnAttachedTo("ThunderdomeRule", map.GridCoords));
            var spawning = server.System<SharedStationSpawningSystem>();
            var inventory = server.System<InventorySystem>();
            foreach (var id in new[] { "FireAxe", "Enforcer", "Viper", "Cobra", "LaserCarbine",
                         "Estoc", "Atreides", "Deckard", "CaptainSabre", "LaserPistols", "AdvancedLaser" })
            {
                var entry = rule.WeaponLoadouts.Single(w => w.Gear == "Thunderdome" + id);
                var mob = em.SpawnAttachedTo("MobHuman", map.GridCoords);
                spawning.EquipStartingGear(mob, rule.Gear);
                spawning.EquipStartingGear(mob, entry.Gear);
                Assert.That(inventory.TryGetSlotEntity(mob, "suitstorage", out var item), Is.True, id);
                var stored = em.GetComponent<MetaDataComponent>(item!.Value).EntityPrototype!.ID;
                if (id is "LaserCarbine" or "LaserPistols" or "AdvancedLaser")
                {
                    Assert.That(stored, Is.EqualTo("PortableRecharger"));
                    var held = server.System<SharedHandsSystem>().EnumerateHeld(mob).Single();
                    Assert.That(em.GetComponent<MetaDataComponent>(held).EntityPrototype!.ID, Is.EqualTo(entry.Sprite));
                }
                else
                    Assert.That(stored, Is.EqualTo(entry.Sprite));
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LargeMapHasSeventeenStartsAndRandomOnlyGivesRealKits()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var rule = em.GetComponent<ThunderdomeRuleComponent>(em.SpawnAttachedTo("ThunderdomeLargeRule", map.GridCoords));
            var system = server.System<ThunderdomeRuleSystem>();
            var pool = rule.WeaponLoadouts.Select(w => w.Gear).ToList();
            Assert.That(pool.Distinct().Count(), Is.EqualTo(24));
            var random = pool.IndexOf("ThunderdomeRandom");
            Assert.That(random, Is.GreaterThanOrEqualTo(0));
            Assert.That(system.ResolveLoadout(-1, rule), Is.Null);
            Assert.That(system.ResolveLoadout(pool.Count, rule), Is.Null);
            pool.RemoveAt(random);
            for (var i = 0; i < 100; i++)
                Assert.That(pool, Does.Contain(system.ResolveLoadout(random, rule)));

            Assert.That(server.System<MapLoaderSystem>().TryLoadMap(
                new ResPath("/Maps/_Pirate/Nonstations/thunderdome.yml"), out var arena, out _,
                DeserializationOptions.Default with { InitializeMaps = true }), Is.True);
            var id = arena!.Value.Comp.MapId;
            Assert.That(em.EntityQuery<SpawnPointComponent, TransformComponent>()
                .Count(p => p.Item1.SpawnType == SpawnPointType.LateJoin && p.Item2.MapID == id), Is.EqualTo(17));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PrivateRangeResetsBothTargetsAndCleansUpAfterLeaving()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var lane = new ThunderdomePracticeRequest();
        EntityUid user = default;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            em.EventBus.RaiseEvent(EventSource.Local, ref lane);
            Assert.That(lane.Map, Is.Not.Null);
            user = em.SpawnAttachedTo("MobHuman", lane.Coordinates!.Value);
            em.EnsureComponent<ThunderdomePlayerComponent>(user).PracticeMap = lane.Map;
            var ids = em.AllEntityQueryEnumerator<ThunderdomeDummyComponent, DamageableComponent>();
            var hits = 0;
            while (ids.MoveNext(out var uid, out _, out var damageable))
            {
                var hit = new DamageSpecifier(server.ProtoMan.Index<DamageTypePrototype>("Piercing"), 20);
                server.System<DamageableSystem>().ChangeDamage(uid, hit, origin: user);
                var armored = em.GetComponent<MetaDataComponent>(uid).EntityPrototype!.ID == "ThunderdomeArmoredDummy";
                Assert.That(damageable.TotalDamage.Float(), Is.EqualTo(armored ? 11f : 20f).Within(0.1));
                hits++;
            }
            Assert.That(hits, Is.EqualTo(2));
        });
        await server.WaitRunTicks(server.Timing.TickRate * 6);
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var targets = em.EntityQuery<ThunderdomeDummyComponent, DamageableComponent>().ToArray();
            Assert.That(targets, Has.Length.EqualTo(2));
            Assert.That(targets.All(t => t.Item2.TotalDamage == 0), Is.True);
            em.DeleteEntity(user);
        });
        await server.WaitRunTicks(2);
        await server.WaitAssertion(() => Assert.That(server.EntMan.EntityExists(lane.Map!.Value), Is.False));
        await pair.CleanReturnAsync();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task OnlySelectedOpponentCanTriggerCounterWithSameHand(bool swap)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var loc = server.ResolveDependency<ILocalizationManager>();
            var culture = loc.DefaultCulture;
            try
            {
                loc.SetCulture(CultureInfo.GetCultureInfo("uk-UA"));
                var em = server.EntMan;
                var fighter = em.SpawnAttachedTo("MobHuman", map.GridCoords);
                var opponent = em.SpawnAttachedTo("MobHuman", map.GridCoords.Offset(Vector2.UnitX));
                var system = server.System<ThunderdomeCounterSystem>();
                em.EnsureComponent<ThunderdomePlayerComponent>(fighter);
                em.EnsureComponent<ThunderdomePlayerComponent>(opponent);
                server.System<SharedStationSpawningSystem>().EquipStartingGear(fighter, "ThunderdomeCounter");
                Assert.That(system.TryPrepare(fighter, opponent), Is.False);
                server.System<SharedCombatModeSystem>().SetInCombatMode(fighter, true);
                Assert.That(system.TryPrepare(fighter, opponent), Is.True);
                Assert.That(system.TryPrepare(fighter, opponent), Is.False);
                var stranger = new BeforeHarmfulActionEvent(fighter, HarmfulActionType.Harm);
                em.EventBus.RaiseLocalEvent(fighter, stranger);
                Assert.That(stranger.Cancelled, Is.False);
                var hands = server.System<SharedHandsSystem>();
                if (swap)
                {
                    var comp = em.GetComponent<HandsComponent>(fighter);
                    hands.TrySetActiveHand(fighter, comp.SortedHands.First(x => x != comp.ActiveHandId));
                }

                var incoming = new BeforeHarmfulActionEvent(opponent, HarmfulActionType.Harm);
                em.EventBus.RaiseLocalEvent(fighter, incoming);
                Assert.That(incoming.Cancelled, Is.EqualTo(!swap));
                Assert.That(hands.GetActiveItem(fighter).HasValue, Is.EqualTo(!swap));
                if (!swap)
                    Assert.That(em.GetComponent<DamageableComponent>(opponent).TotalDamage > 0, Is.True);
            }
            finally
            {
                loc.SetCulture(culture!);
            }
        });
        await pair.CleanReturnAsync();
    }
}
