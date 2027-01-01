// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server._Pirate.Bitrunning;
using Content.Server.Cargo.Components;
using Content.Server.NPC.Components;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Components;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Systems;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Actions;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Inventory;
using Content.Shared.Magic;
using Content.Shared.Projectiles;
using Content.Shared.StatusEffectNew;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Marker;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Spawners;

namespace Content.IntegrationTests.Tests._Pirate.Bitrunning;

[TestFixture]
public sealed class BitrunningItemsTest
{
    [TestCase("pirate-bitrunning-health-damage", 85)]
    [TestCase("pirate-bitrunning-health-wound", 80)]
    public async Task MedicalStationTreatsAnIsolatedArmInjury(string treatment, int charge)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        EntityUid patient = default;
        EntityUid station = default;
        float Injury()
        {
            if (treatment == "pirate-bitrunning-health-damage")
                return em.GetComponent<DamageableComponent>(patient).Damage.DamageDict["Blunt"].Float();

            return server.System<WoundSystem>().TryGetAllOwnerWounds(patient, out var wounds)
                ? wounds.Sum(w => w.Comp.WoundSeverityPoint.Float())
                : 0f;
        }

        var before = 0f;
        await server.WaitAssertion(() =>
        {
            patient = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            station = em.SpawnAttachedTo("PirateBitrunningHealthStation", map.GridCoords);
            // Blunt starts bleeding at 8 and can inflict random bone trauma from 12.
            server.System<DamageableSystem>().TryChangeDamage(patient,
                new DamageSpecifier { DamageDict = { ["Blunt"] = 10 } },
                ignoreResistances: true, targetPart: TargetBodyPart.LeftArm, canMiss: false);
            before = Injury();
            Assert.That(before, Is.Positive);
            if (treatment == "pirate-bitrunning-health-wound")
            {
                Assert.That(server.System<WoundSystem>().TryGetAllOwnerWounds(patient, out var wounds), Is.True);
                Assert.That(em.GetComponent<BleedInflicterComponent>(wounds.Single().Owner).IsBleeding, Is.True);
            }
            var health = server.System<PirateBitrunningSystem>().HealthPercent(patient,
                em.GetComponent<DamageableComponent>(patient));
            Assert.That(health, Is.EqualTo(100f), "An injured arm does not bring a human closer to critical condition.");
            var verb = server.System<SharedVerbSystem>().GetLocalVerbs(station, patient, typeof(InteractionVerb))
                .Single(v => v.Text == Loc.GetString(treatment));
            verb.Act!();

            // Complete the real action before exposure on the test grid can cause unrelated injuries.
            var action = em.GetComponent<DoAfterComponent>(patient).DoAfters.Values.Single().Args;
            Assert.That(action.Target, Is.EqualTo(station));
            action.Delay = TimeSpan.Zero;
        });
        await pair.RunTicksSync(2);
        await server.WaitAssertion(() =>
        {
            Assert.That(Injury(), Is.LessThan(before));
            Assert.That(em.GetComponent<PirateBitrunningHealthStationComponent>(station).Charge, Is.EqualTo(charge));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DisksGrantSelectedGearAndUsableProgramsOnlyToAvatar()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var actions = server.System<SharedActionsSystem>();
            var hands = server.System<SharedHandsSystem>();
            var storage = server.System<SharedStorageSystem>();
            EntityUid Spawn(string id) => em.SpawnAttachedTo(id, map.GridCoords);
            string Id(EntityUid uid) => em.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID;
            var user = Spawn("MobHuman");
            var avatar = Spawn("MobHuman");
            var bag = Spawn("ClothingBackpack");
            Assert.That(server.System<InventorySystem>().TryEquip(user, bag, "back", force: true), Is.True);

            EntityUid Select(string prototype)
            {
                var disk = Spawn(prototype);
                Assert.That(hands.TryPickupAnyHand(user, disk), Is.True);
                var use = new UseInHandEvent(user);
                em.EventBus.RaiseLocalEvent(disk, use);
                Assert.That(use.Handled, Is.True);
                return disk;
            }

            var program = Select("PirateBitrunnerProgramComplex");
            Assert.That(storage.Insert(bag, program, out _), Is.True);
            var storedGear = Select("PirateBitrunnerGearComplex");
            em.EventBus.RaiseLocalEvent(storedGear, new UseInHandEvent(user));
            Assert.That(storage.Insert(bag, storedGear, out _), Is.True);
            Select("PirateBitrunnerProgramComplex");
            var gear = Select("PirateBitrunnerGearComplex");
            em.EventBus.RaiseLocalEvent(gear, new UseInHandEvent(user));
            int Cases() => em.EntityQuery<MetaDataComponent>().Count(meta => meta.EntityPrototype?.ID == "PirateBitrunnerPistolCase");
            var before = Cases();
            server.System<PirateBitrunnerDiskSystem>().LoadAvatarGear(user, avatar);

            var fireball = actions.GetActions(avatar).Single(action => Id(action.Owner) == "ActionFireball");
            Assert.That(server.System<SharedMagicSystem>().PassesSpellPrerequisites(fireball.Owner, avatar), Is.True);
            Assert.That(actions.GetActions(user).Any(action => Id(action.Owner) == "ActionFireball"), Is.False);
            Assert.That(hands.EnumerateHeld(avatar).Count(item => Id(item) == "PirateBitrunnerPistolCase"), Is.EqualTo(2));
            Assert.That(Cases() - before, Is.EqualTo(2), "One case per physical disk.");
            Assert.That(hands.EnumerateHeld(user), Does.Contain(gear));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AcceleratorRechargesOnHitAndRefreshesModifiersOnEjection()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var slots = server.System<ItemSlotsSystem>();
            var avatar = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            em.EnsureComponent<PirateBitrunningAvatarComponent>(avatar);
            var weapon = em.SpawnAttachedTo("WeaponProtoKineticAccelerator", map.GridCoords);
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(avatar, weapon), Is.True);
            var gun = em.GetComponent<GunComponent>(weapon);
            var recharge = em.GetComponent<RechargeBasicEntityAmmoComponent>(weapon);
            var initialRate = gun.FireRateModified;
            var initialSpeed = gun.ProjectileSpeedModified;
            var repeater = em.SpawnAttachedTo("PirateBitrunnerRepeater", map.GridCoords);
            Assert.That(slots.TryInsert(weapon, "upgrade_slot_1", repeater, null), Is.True);
            Assert.That(gun.FireRateModified, Is.GreaterThan(initialRate));

            var take = new TakeAmmoEvent(1, [], map.GridCoords, avatar);
            em.EventBus.RaiseLocalEvent(weapon, take);
            var projectile = take.Ammo.Single().Entity!.Value;
            var shot = new GunShotEvent(avatar, take.Ammo);
            em.EventBus.RaiseLocalEvent(weapon, ref shot);
            Assert.That(recharge.NextCharge, Is.EqualTo(server.Timing.CurTime + TimeSpan.FromSeconds(3)));

            var target = em.SpawnAttachedTo("MobBearSpace", map.GridCoords);
            var hit = new ProjectileHitEvent(new DamageSpecifier(), target, avatar);
            em.EventBus.RaiseLocalEvent(projectile, ref hit);
            Assert.That(recharge.NextCharge, Is.EqualTo(server.Timing.CurTime + TimeSpan.FromSeconds(0.75)));
            Assert.That(1f / gun.FireRateModified, Is.LessThanOrEqualTo(0.75f));

            Assert.That(slots.TryEject(weapon, "upgrade_slot_1", null, out var removed, doAfter: false), Is.True);
            Assert.That(removed, Is.EqualTo(repeater));
            Assert.That(gun.FireRateModified, Is.EqualTo(initialRate));

            var rapid = em.SpawnAttachedTo("PKAUpgradeFireRate", map.GridCoords);
            var range = em.SpawnAttachedTo("PKAUpgradeRange", map.GridCoords);
            Assert.That(slots.TryInsert(weapon, "upgrade_slot_1", rapid, null), Is.True);
            Assert.That(slots.TryInsert(weapon, "upgrade_slot_2", range, null), Is.True);
            Assert.That(gun.FireRateModified, Is.GreaterThan(initialRate));
            Assert.That(slots.TryEject(weapon, "upgrade_slot_1", null, out _, doAfter: false), Is.True);
            Assert.That(gun.FireRateModified, Is.EqualTo(initialRate));
            Assert.That(gun.ProjectileSpeedModified, Is.GreaterThan(initialSpeed));
            Assert.That(slots.TryEject(weapon, "upgrade_slot_2", null, out _, doAfter: false), Is.True);
            Assert.That(gun.ProjectileSpeedModified, Is.EqualTo(initialSpeed));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task KineticShotsPassThroughHumanoidsAndBlastNearbyFaunaOnce()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var slots = server.System<ItemSlotsSystem>();
            var tile = server.System<SharedMapSystem>();
            tile.SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
            tile.SetTile(map.Grid, new Vector2i(1, 1), map.Tile.Tile);
            tile.SetTile(map.Grid, new Vector2i(2, 0), map.Tile.Tile);
            EntityUid Spawn(string id, int x = 0, int y = 0) =>
                em.SpawnAttachedTo(id, new EntityCoordinates(map.Grid.Owner, x + 0.5f, y + 0.5f));

            var avatar = Spawn("MobHuman");
            em.EnsureComponent<PirateBitrunningAvatarComponent>(avatar);
            var weapon = Spawn("WeaponProtoKineticAccelerator");
            Assert.That(slots.TryInsert(weapon, "upgrade_slot_1", Spawn("PirateBitrunnerHumanPassthrough"), null), Is.True);
            Assert.That(slots.TryInsert(weapon, "upgrade_slot_2", Spawn("PirateBitrunnerOffensiveExplosion"), null), Is.True);
            var human = Spawn("MobHuman");
            var direct = Spawn("MobGoliath");
            var adjacent = Spawn("MobGoliath", 1, 1);
            var far = Spawn("MobGoliath", 2);

            EntityUid Fire()
            {
                var bolt = Spawn("BulletKinetic");
                var shot = new GunShotEvent(avatar, [(bolt, server.System<SharedGunSystem>().EnsureShootable(bolt))]);
                em.EventBus.RaiseLocalEvent(weapon, ref shot);
                return bolt;
            }

            var projectile = Fire();
            bool Skips(EntityUid other)
            {
                var collision = new PreventCollideEvent(projectile, other,
                    em.GetComponent<PhysicsComponent>(projectile), em.GetComponent<PhysicsComponent>(other),
                    em.GetComponent<FixturesComponent>(projectile).Fixtures["projectile"],
                    em.GetComponent<FixturesComponent>(other).Fixtures.Values.First());
                em.EventBus.RaiseLocalEvent(projectile, ref collision);
                return collision.Cancelled;
            }

            Assert.That(Skips(human), Is.True);
            Assert.That(Skips(direct), Is.False);

            float Damage(EntityUid uid) => em.GetComponent<DamageableComponent>(uid).TotalDamage.Float();
            var hit = new ProjectileHitEvent(em.GetComponent<ProjectileComponent>(projectile).Damage, direct, avatar);
            em.EventBus.RaiseLocalEvent(projectile, ref hit);
            var splash = Damage(adjacent);
            Assert.That(splash, Is.Positive);
            Assert.That(Damage(direct), Is.Zero, "The normal projectile hit supplies the direct damage.");
            var expired = new TimedDespawnEvent();
            em.EventBus.RaiseLocalEvent(projectile, ref expired);
            Assert.That(Damage(adjacent), Is.EqualTo(splash));
            em.EventBus.RaiseLocalEvent(Fire(), ref expired);
            Assert.That(Damage(adjacent), Is.GreaterThan(splash));
            Assert.That(Damage(human), Is.Zero);
            Assert.That(Damage(far), Is.Zero);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CrusherIgnoresUnownedMarkerButCanDetonateOnSecondHit()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var avatar = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            em.EnsureComponent<PirateBitrunningAvatarComponent>(avatar);
            var weapon = em.SpawnAttachedTo("WeaponCrusher", map.GridCoords);
            var eye = em.SpawnAttachedTo("PirateBitrunnerMinerEye", map.GridCoords);
            Assert.That(server.System<ItemSlotsSystem>().TryInsert(weapon, "upgrade_slot_handle", eye, null), Is.True);
            var target = em.SpawnAttachedTo("MobBearSpace", map.GridCoords);
            var marker = em.EnsureComponent<DamageMarkerComponent>(target);
            Assert.That(marker.Marker, Is.Not.EqualTo(weapon));

            void Swing() => em.EventBus.RaiseLocalEvent(weapon,
                new MeleeHitEvent([target], avatar, weapon, new DamageSpecifier(), null, map.GridCoords));

            Swing();
            Assert.That(em.HasComponent<PirateBitrunningMinerWardComponent>(avatar), Is.False);
            Swing();
            Assert.That(em.HasComponent<PirateBitrunningMinerWardComponent>(avatar), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CrusherTrophiesConsumeMarksAndStopWorkingWhenRemoved()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var slots = server.System<ItemSlotsSystem>();
            EntityUid Spawn(string id) => em.SpawnAttachedTo(id, map.GridCoords);
            var avatar = Spawn("MobHuman");
            em.EnsureComponent<PirateBitrunningAvatarComponent>(avatar);
            em.EnsureComponent<PirateBitrunningCombatantComponent>(avatar);
            var weapon = Spawn("WeaponCrusher");
            var target = Spawn("MobBearSpace");
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(avatar, weapon), Is.True);

            void Swing() => em.EventBus.RaiseLocalEvent(weapon,
                new MeleeHitEvent([target], avatar, weapon, new DamageSpecifier(), null, map.GridCoords));
            void Counter() => em.EventBus.RaiseLocalEvent(avatar, new DamageChangedEvent(
                em.GetComponent<DamageableComponent>(avatar), new DamageSpecifier { DamageDict = { ["Blunt"] = 1 } }, false, target));
            float Damage() => em.GetComponent<DamageableComponent>(target).TotalDamage.Float();
            float SwingDelay()
            {
                var rate = new GetMeleeAttackRateEvent(weapon, 1, 1, avatar);
                em.EventBus.RaiseLocalEvent(weapon, ref rate);
                return 1 / (rate.Rate * rate.Multipliers);
            }

            Assert.That(slots.TryInsert(weapon, "upgrade_slot_blade", Spawn("PirateBitrunnerMagmaWing"), null), Is.True);
            Swing();
            Counter();
            var blast = Damage();
            Assert.That(blast, Is.Positive);
            Counter();
            Assert.That(Damage(), Is.EqualTo(blast));
            Swing();
            Assert.That(slots.TryEject(weapon, "upgrade_slot_blade", null, out _, doAfter: false), Is.True);
            Counter();
            Assert.That(Damage(), Is.EqualTo(blast));

            var ranged = em.EnsureComponent<NPCRangedCombatComponent>(target);
            var effects = server.System<StatusEffectsSystem>();
            Assert.That(slots.TryInsert(weapon, "upgrade_slot_blade", Spawn("PirateBitrunnerWatcherWing"), null), Is.True);
            Assert.That(slots.TryInsert(weapon, "upgrade_slot_handle", Spawn("PirateBitrunnerWolfEar"), null), Is.True);
            Swing();
            Assert.That(effects.TryGetStatusEffect(avatar, "PirateBitrunningWolfSpeed", out _), Is.False);
            Swing();
            Assert.That(ranged.ShootAccumulator, Is.EqualTo(-0.5f));
            Assert.That(effects.TryGetStatusEffect(avatar, "PirateBitrunningWolfSpeed", out _), Is.True);

            Assert.That(slots.TryEject(weapon, "upgrade_slot_handle", null, out _, doAfter: false), Is.True);
            Assert.That(slots.TryInsert(weapon, "upgrade_slot_main", Spawn("PirateBitrunnerBlasterTubes"), null), Is.True);
            Assert.That(slots.TryInsert(weapon, "upgrade_slot_handle", Spawn("PirateBitrunnerLegionSkull"), null), Is.True);
            Assert.That(SwingDelay(), Is.EqualTo(0.7f).Within(0.001f));
            var gun = em.GetComponent<GunComponent>(weapon);
            Assert.That(gun.FireRateModified, Is.EqualTo(5f));
            var shot = new GunShotEvent(avatar, []);
            em.EventBus.RaiseLocalEvent(weapon, ref shot);
            Assert.That(em.GetComponent<RechargeBasicEntityAmmoComponent>(weapon).NextCharge,
                Is.EqualTo(server.Timing.CurTime + TimeSpan.FromSeconds(0.2)));
            Assert.That(slots.TryEject(weapon, "upgrade_slot_handle", null, out _, doAfter: false), Is.True);
            Assert.That(SwingDelay(), Is.EqualTo(1f));
            Assert.That(gun.FireRateModified, Is.EqualTo(2f));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OpeningRewardForfeitsPremiumAndPaysOnce()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var storage = server.System<SharedEntityStorageSystem>();
            var crate = em.SpawnAttachedTo("PirateLootCrateDecryptedTier4", map.GridCoords);
            var price = em.GetComponent<StaticPriceComponent>(crate);

            int CashCount() => em.EntityQuery<MetaDataComponent>().Count(meta => meta.EntityPrototype?.ID == "SpaceCash5000");

            var before = CashCount();
            Assert.That(price.Price, Is.EqualTo(55000));
            storage.OpenStorage(crate);
            Assert.That(price.Price, Is.EqualTo(75));
            Assert.That(em.HasComponent<PirateBitrunningRewardComponent>(crate), Is.False);
            Assert.That(CashCount() - before, Is.EqualTo(1));
            storage.CloseStorage(crate);
            storage.OpenStorage(crate);
            Assert.That(CashCount() - before, Is.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }
}
