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
using Content.Shared.Stacks;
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
            string? Id(EntityUid uid) => em.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID;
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
            Assert.That(hands.EnumerateHeld(avatar).Any(item => Id(item) == "WeaponPistolMk58"), Is.True);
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
            var stacks = server.System<SharedStackSystem>();
            var crate = em.SpawnAttachedTo("PirateLootCrateDecryptedXeno", map.GridCoords);
            var price = em.GetComponent<StaticPriceComponent>(crate);

            int IronCount()
            {
                var count = 0;
                var query = em.AllEntityQueryEnumerator<StackComponent, MetaDataComponent>();
                while (query.MoveNext(out var uid, out var stack, out var meta))
                {
                    if (meta.EntityPrototype?.ID == "SteelOre")
                        count += stacks.GetCount((uid, stack));
                }

                return count;
            }

            var before = IronCount();
            Assert.That(price.Price, Is.EqualTo(3000));
            storage.OpenStorage(crate);
            Assert.That(price.Price, Is.EqualTo(75));
            Assert.That(em.HasComponent<PirateBitrunningRewardComponent>(crate), Is.False);
            Assert.That(IronCount() - before, Is.EqualTo(12));
            storage.CloseStorage(crate);
            storage.OpenStorage(crate);
            Assert.That(IronCount() - before, Is.EqualTo(12));
        });
        await pair.CleanReturnAsync();
    }
}
