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
using Content.Shared.Ghost;
using Content.Shared.Hands.Components;
using Content.Shared.Interaction.Events;
using Content.Shared.Mind;
using Content.Shared.Roles;
using Content.Shared.Storage;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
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
                if (server.ProtoMan.Index<StartingGearPrototype>(entry.Gear).Storage.TryGetValue("back", out var expected))
                {
                    Assert.That(inventory.TryGetSlotEntity(mob, "back", out var pack), Is.True);
                    var contents = em.GetComponent<StorageComponent>(pack!.Value).Container.ContainedEntities;
                    string Prototype(EntityUid uid) => em.GetComponent<MetaDataComponent>(uid).EntityPrototype!.ID;
                    foreach (var group in expected.GroupBy(proto => proto.Id))
                        Assert.That(contents.Count(uid => Prototype(uid) == group.Key), Is.EqualTo(group.Count()), id);

                    if (id == "Deckard")
                    {
                        var guns = server.System<SharedGunSystem>();
                        var gun = item!.Value;
                        var cylinder = em.GetComponent<RevolverAmmoProviderComponent>(gun);
                        var loader = contents.First(uid => Prototype(uid) == "SpeedLoaderMagnum");
                        Assert.That(guns.GetAmmoCount(gun), Is.EqualTo(5));
                        Assert.That(guns.GetAmmoCount(loader), Is.EqualTo(6));
                        guns.EmptyRevolver((gun, cylinder), mob);
                        Assert.That(guns.TryRevolverInsert((gun, cylinder), loader, mob), Is.True);
                        Assert.That(guns.GetAmmoCount(gun), Is.EqualTo(5));
                        Assert.That(guns.GetAmmoCount(loader), Is.EqualTo(1));
                    }
                }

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
                var hit = new DamageSpecifier(server.ProtoMan.Index(new ProtoId<DamageTypePrototype>("Piercing")), 20);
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

    [Test]
    public async Task GhostLeavesPrivateLaneWithOriginalMindAndNoCombatStats()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true, Connected = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var session = pair.Player!;
        EntityUid lane = default;
        EntityUid original = default;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var minds = server.System<SharedMindSystem>();
            var ruleId = em.SpawnAttachedTo("ThunderdomeRule", map.GridCoords);
            var rule = em.GetComponent<ThunderdomeRuleComponent>(ruleId);
            rule.Active = true;
            rule.ArenaMap = em.GetComponent<TransformComponent>(ruleId).MapID;
            var ghost = em.SpawnAttachedTo("MobObserver", map.GridCoords);
            var mind = minds.CreateMind(session.UserId, session.Name);
            original = mind.Owner;
            minds.TransferTo(mind, ghost, ghostCheckOverride: true);
            var dome = server.System<ThunderdomeRuleSystem>();
            dome.SpawnPlayer(session, ruleId, -1, practice: true);
            Assert.That(session.AttachedEntity, Is.EqualTo(ghost));
            dome.SpawnPlayer(session, ruleId, 0, practice: true);
            var fighter = session.AttachedEntity!.Value;
            var player = em.GetComponent<ThunderdomePlayerComponent>(fighter);
            lane = player.PracticeMap!.Value;
            Assert.That(rule.Players, Is.Empty);
            var exit = new SuicideGhostEvent(fighter);
            em.EventBus.RaiseLocalEvent(fighter, exit);
            Assert.That(exit.Handled, Is.True);
            Assert.That(em.GetComponent<TransformComponent>(session.AttachedEntity!.Value).MapID,
                Is.EqualTo(rule.ArenaMap), "The observer must leave the lane before the next decal update.");
            Assert.That(rule.Deaths, Is.Empty);
            Assert.That(rule.Kills, Is.Empty);
        });
        await pair.RunTicksSync(3);
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            Assert.That(em.EntityExists(lane), Is.False);
            var observer = session.AttachedEntity!.Value;
            Assert.That(em.HasComponent<GhostComponent>(observer), Is.True);
            Assert.That(em.GetComponent<TransformComponent>(observer).MapID,
                Is.EqualTo(em.GetComponent<TransformComponent>(map.GridCoords.EntityId).MapID));
            Assert.That(server.System<SharedMindSystem>().TryGetMind(observer, out var restored, out _), Is.True);
            Assert.That(restored, Is.EqualTo(original));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(false, false, false)]
    [TestCase(true, false, false)]
    [TestCase(false, true, false)]
    [TestCase(false, false, true)]
    public async Task CounterRequiresSameHandOpenWindowAndAnUnblockedHit(bool swap, bool expired, bool mutual)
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

                if (expired)
                {
                    em.GetComponent<ThunderdomeCounterComponent>(fighter).WindowEnds = TimeSpan.Zero;
                    Assert.That(system.TryPrepare(fighter, opponent), Is.False);
                }

                if (mutual)
                {
                    server.System<SharedStationSpawningSystem>().EquipStartingGear(opponent, "ThunderdomeCounter");
                    server.System<SharedCombatModeSystem>().SetInCombatMode(opponent, true);
                    Assert.That(system.TryPrepare(opponent, fighter), Is.True);
                }

                var incoming = new BeforeHarmfulActionEvent(opponent, HarmfulActionType.Harm);
                em.EventBus.RaiseLocalEvent(fighter, incoming);
                var triggered = !swap && !expired;
                Assert.That(incoming.Cancelled, Is.EqualTo(triggered));
                Assert.That(hands.GetActiveItem(fighter).HasValue, Is.EqualTo(triggered));
                Assert.That(em.GetComponent<DamageableComponent>(opponent).TotalDamage > 0,
                    Is.EqualTo(triggered && !mutual));
                Assert.That(em.GetComponent<DamageableComponent>(fighter).TotalDamage > 0, Is.EqualTo(mutual));
            }
            finally
            {
                loc.SetCulture(culture!);
            }
        });
        await pair.CleanReturnAsync();
    }
}
