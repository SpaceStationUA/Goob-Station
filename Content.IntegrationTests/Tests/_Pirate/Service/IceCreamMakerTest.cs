// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server.Kitchen.Components;
using Content.Server.Kitchen.EntitySystems;
using Content.Server.Power.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Kitchen;
using Content.Shared.Storage.Components;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Service;

[TestFixture]
public sealed class IceCreamMakerTest
{
    [Test]
    public async Task StarterCrateAndBananaSplit()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var containers = server.System<SharedContainerSystem>();
        var cooking = server.System<MicrowaveSystem>();
        var solutions = server.System<SharedSolutionContainerSystem>();

        await server.WaitAssertion(() =>
        {
            var crate = em.SpawnEntity("CrateServiceIceCreamMakerStarter", map.GridCoords);
            var contents = em.GetComponent<EntityStorageComponent>(crate).Contents.ContainedEntities;
            string? Id(EntityUid item) => em.GetComponent<MetaDataComponent>(item).EntityPrototype?.ID;
            EntityUid Find(string id) => contents.First(i => Id(i) == id);
            Assert.That(contents.Count(i => Id(i) == "DrinkGlass"), Is.EqualTo(5));
            Assert.That(contents.Count(i => Id(i) == "IceCreamMakerFlatpack"), Is.EqualTo(1));

            var maker = em.SpawnEntity("IceCreamMaker", map.GridCoords);
            var device = em.GetComponent<MicrowaveComponent>(maker);
            var power = em.GetComponent<ApcPowerReceiverComponent>(maker);
            var glass = Find("DrinkGlass");
            var ice = Find("JugIceCream");
            var cocoa = Find("JugCocoaPowder");
            var banana = em.SpawnEntity("FoodBanana", map.GridCoords);
            var berries = Find("FoodBerries");
            foreach (var item in new[] { glass, ice, cocoa, banana, berries })
                Assert.That(containers.Insert(item, device.Storage), Is.True);

            power.Powered = false;
            cooking.Wzhzhzh(maker, device, null);
            Assert.That(em.HasComponent<ActiveMicrowaveComponent>(maker), Is.False);
            power.Powered = true;
            cooking.Wzhzhzh(maker, device, null);
            var active = em.GetComponent<ActiveMicrowaveComponent>(maker);
            Assert.That(active.PortionedRecipe.Item1?.ID, Is.EqualTo("RecipeBananaSplitIceCream"));
            Assert.That(active.CookTimeRemaining, Is.EqualTo(5f));
            Assert.That(power.Load, Is.EqualTo(300f));
            cooking.Update(4);
            Assert.That(em.Deleted(glass), Is.False);
            cooking.Update(1);
            Assert.That(em.Deleted(glass) && em.Deleted(banana) && em.Deleted(berries), Is.True);
            Assert.That(solutions.GetTotalPrototypeQuantity(ice, "IceCream").Float(), Is.EqualTo(230f));
            Assert.That(solutions.GetTotalPrototypeQuantity(cocoa, "CocoaPowder").Float(), Is.EqualTo(235f));
            Assert.That(em.EntityQuery<MetaDataComponent>().Count(m => m.EntityPrototype?.ID == "FoodBananaSplitIceCream"), Is.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CookingDevicesAndBatchLimits()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        await server.WaitAssertion(() =>
        {
            var microwave = em.GetComponent<MicrowaveComponent>(em.SpawnEntity("KitchenMicrowave", map.GridCoords));
            var freezer = em.GetComponent<MicrowaveComponent>(em.SpawnEntity("IceCreamMaker", map.GridCoords));
            var cook = server.ProtoMan.Index<FoodRecipePrototype>("RecipeBun");
            var dessert = server.ProtoMan.Index<FoodRecipePrototype>("RecipePistachioIceCream");
            microwave.CurrentCookTimerTime = freezer.CurrentCookTimerTime = 10;
            int Buns(MicrowaveComponent device) =>
                MicrowaveSystem.CanSatisfyRecipe(device, cook, new() { ["FoodDoughSlice"] = 1 }, new()).Item2;
            int Scoops(MicrowaveComponent device, int quantity) =>
                MicrowaveSystem.CanSatisfyRecipe(device, dessert,
                    new() { ["DrinkGlass"] = 3, ["FoodSnackPistachios"] = 3 },
                    new() { ["IceCream"] = quantity }).Item2;
            Assert.That(Buns(freezer), Is.Zero);
            Assert.That(Buns(microwave), Is.EqualTo(1));
            Assert.That(Scoops(microwave, 60), Is.Zero);
            Assert.That(Scoops(freezer, 19), Is.Zero);
            Assert.That(Scoops(freezer, 39), Is.EqualTo(1));
            Assert.That(Scoops(freezer, 60), Is.EqualTo(2));
        });
        await pair.CleanReturnAsync();
    }
}
