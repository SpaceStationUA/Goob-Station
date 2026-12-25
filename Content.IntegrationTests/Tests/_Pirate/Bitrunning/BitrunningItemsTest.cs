// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server._Pirate.Bitrunning;
using Content.Server.Cargo.Components;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Actions;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Inventory;
using Content.Shared.Magic;
using Content.Shared.Projectiles;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Weapons.Marker;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Bitrunning;

[TestFixture]
public sealed class BitrunningItemsTest
{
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
            Select("PirateBitrunnerProgramComplex");
            var gear = Select("PirateBitrunnerGearComplex");
            em.EventBus.RaiseLocalEvent(gear, new UseInHandEvent(user));
            server.System<PirateBitrunnerDiskSystem>().LoadAvatarGear(user, avatar);

            var fireball = actions.GetActions(avatar).Single(action => Id(action.Owner) == "ActionFireball");
            Assert.That(server.System<SharedMagicSystem>().PassesSpellPrerequisites(fireball.Owner, avatar), Is.True);
            Assert.That(actions.GetActions(user).Any(action => Id(action.Owner) == "ActionFireball"), Is.False);
            Assert.That(hands.EnumerateHeld(avatar).Any(item => Id(item) == "PirateBitrunnerPistolCase"), Is.True);
            Assert.That(hands.EnumerateHeld(user), Does.Contain(gear));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RepeaterShortensHitCooldownAndRevertsWhenEjectedInHand()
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
