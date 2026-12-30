// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.IntegrationTests.Tests.Interaction;
using Content.Server.VendingMachines;
using Content.Shared.VendingMachines;

namespace Content.IntegrationTests.Tests._Pirate;

public sealed class ReturnedStockTest : InteractionTest
{
    [Test]
    public async Task RestockAndVendReturnTheOriginalItem()
    {
        await SpawnTarget("VendingMachineGames");
        await SpawnEntity("APCBasic", SEntMan.GetCoordinates(TargetCoords));
        await RunTicks(2);
        var machine = STarget!.Value;
        var system = Server.System<VendingMachineSystem>();
        var vendor = SEntMan.GetComponent<VendingMachineComponent>(machine);
        var stock = vendor.Inventory["d6Dice"];
        var initial = stock.Amount;
        var original = ToServer(await PlaceInHands("d6Dice"));
        await Interact();
        await Server.WaitAssertion(() =>
        {
            Assert.That(vendor.ReturnedInventoryContainer.Contains(original), Is.True);
            Assert.That(stock.Amount, Is.EqualTo(initial + 1));
            for (var i = 0; i < 3; i++)
                system.RestockInventoryFromPrototype(machine);
            Assert.That(stock.Amount, Is.EqualTo(3 * initial + 1));
            system.TryEjectVendorItem(machine, InventoryType.Regular, "d6Dice", false);
            system.EjectRandom(machine, throwItem: true, forceEject: true);
            Assert.That(vendor.NextItemToEject, Is.EqualTo("d6Dice"));
            Assert.That(vendor.ReturnedInventoryContainer.Contains(original), Is.True);
        });
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(stock.Amount, Is.EqualTo(3 * initial));
            Assert.That(vendor.ReturnedInventory, Is.Null);
            Assert.That(vendor.ReturnedInventoryContainer.Contains(original), Is.False);
            Assert.That(SEntMan.EntityExists(original), Is.True);
        });
    }

    [Test]
    public async Task MissingReturnCannotBeSold()
    {
        await SpawnTarget("VendingMachineSeedsUnlocked");
        await SpawnEntity("APCBasic", SEntMan.GetCoordinates(TargetCoords));
        await RunTicks(2);
        var machine = STarget!.Value;
        var vendor = SEntMan.GetComponent<VendingMachineComponent>(machine);
        var stock = vendor.Inventory["TomatoSeeds"];
        await Server.WaitPost(() => stock.Amount = 0);
        var original = ToServer(await PlaceInHands("TomatoSeeds"));
        await Interact();
        await Server.WaitAssertion(() =>
        {
            Assert.That(stock.Amount, Is.EqualTo(1));
            SEntMan.DeleteEntity(original);
            vendor.Credits = 1000;
            Server.System<VendingMachineSystem>().AuthorizedVend(machine, SPlayer, InventoryType.Regular, "TomatoSeeds", vendor);
            Assert.That(stock.Amount, Is.Zero);
            Assert.That(vendor.Credits, Is.EqualTo(1000));
            Assert.That(vendor.Ejecting, Is.False);
            Assert.That(vendor.ReturnedInventory, Is.Null);
        });
    }
}
