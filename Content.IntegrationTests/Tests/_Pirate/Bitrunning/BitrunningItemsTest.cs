// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server._Pirate.Bitrunning;
using Content.Server.Cargo.Components;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Actions;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Inventory;
using Content.Shared.Magic;
using Content.Shared.Storage.EntitySystems;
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
