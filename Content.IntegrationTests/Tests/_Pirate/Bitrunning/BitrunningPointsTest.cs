// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server.Mind;
using Content.Server.Power.Components;
using Content.Shared._DV.VendingMachines;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Inventory;
using Content.Shared.VendingMachines;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Bitrunning;

[TestFixture]
public sealed class BitrunningPointsTest
{
    [Test]
    public async Task OnlyThePilotCanSpendPointsWithCargoAccess()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        await server.WaitAssertion(() =>
        {
            var inventory = server.System<InventorySystem>();
            var minds = server.System<MindSystem>();
            var points = server.System<PirateBitrunnerPointsSystem>();
            var shop = server.System<SharedShopVendorSystem>();
            EntityUid Spawn(string id) => em.SpawnAttachedTo(id, map.GridCoords);

            var vendor = Spawn("PirateBitrunnerVendor");
            var power = em.GetComponent<ApcPowerReceiverComponent>(vendor);
            power.NeedsPower = false;
            power.Powered = true;
            var pilot = Spawn("MobHuman");
            var other = Spawn("MobHuman");
            minds.TransferTo(minds.CreateMind(null).Owner, pilot);
            minds.TransferTo(minds.CreateMind(null).Owner, other);

            void Buy(int index)
            {
                var message = new ShopVendorPurchaseMessage(index)
                {
                    Actor = pilot,
                    UiKey = VendingMachineUiKey.Key,
                };
                em.EventBus.RaiseLocalEvent(vendor, message);
            }

            Assert.That(points.Award(pilot, 1), Is.False, "No worn ID.");
            var card = Spawn("PirateBitrunnerIDCard");
            Assert.That(inventory.TryEquip(pilot, card, "id", force: true), Is.True);
            Assert.That(points.Award(pilot, 3), Is.True);
            Assert.That(shop.GetBalance(vendor, pilot), Is.EqualTo(450u));
            Buy(0);
            Assert.That(shop.GetBalance(vendor, pilot), Is.EqualTo(450u), "Insufficient balance.");
            Assert.That(points.Award(pilot, 2), Is.True);

            Assert.That(inventory.TryUnequip(pilot, "id", force: true), Is.True);
            Assert.That(inventory.TryEquip(other, card, "id", force: true), Is.True);
            Assert.That(shop.GetBalance(vendor, other), Is.Zero, "A card cannot transfer the previous owner's balance.");
            Assert.That(inventory.TryEquip(pilot, Spawn("PassengerIDCard"), "id", force: true), Is.True);
            Buy(0);
            Assert.That(shop.GetBalance(vendor, pilot), Is.EqualTo(750u), "Cargo access is required.");

            Assert.That(inventory.TryUnequip(pilot, "id", force: true), Is.True);
            Assert.That(inventory.TryEquip(pilot, Spawn("PirateBitrunnerPDA"), "id", force: true), Is.True);
            power.Powered = false;
            Buy(0);
            Assert.That(shop.GetBalance(vendor, pilot), Is.EqualTo(750u));
            power.Powered = true;
            Assert.That(PirateBitrunnerCargoOrderMessage.Price(750), Is.EqualTo(488u));
            var request = new PirateBitrunnerCargoOrderMessage(0)
            {
                Actor = pilot,
                UiKey = VendingMachineUiKey.Key,
            };
            em.EventBus.RaiseLocalEvent(vendor, request);
            Assert.That(shop.GetBalance(vendor, pilot), Is.EqualTo(750u), "No trade station to receive the order.");
            Buy(0);
            Assert.That(shop.GetBalance(vendor, pilot), Is.Zero);
        });
        await pair.RunSeconds(2);
        await server.WaitAssertion(() =>
        {
            var disk = em.AllEntityUids<PirateBitrunnerDiskComponent>().Single();
            Assert.That(em.GetComponent<MetaDataComponent>(disk).EntityPrototype?.ID, Is.EqualTo("PirateBitrunnerProgramBasic"));
        });
        await pair.CleanReturnAsync();
    }
}
