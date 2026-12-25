// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Shared.Kitchen.Components;
using Content.Shared.Kitchen.EntitySystems;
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

        EntityUid glass = default, ice = default, cocoa = default, banana = default, berries = default;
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
            glass = Find("DrinkGlass");
            ice = Find("JugIceCream");
            cocoa = Find("JugCocoaPowder");
            banana = em.SpawnEntity("FoodBanana", map.GridCoords);
            berries = Find("FoodBerries");
            foreach (var item in new[] { glass, ice, cocoa, banana, berries })
                Assert.That(containers.Insert(item, device.Storage), Is.True);

            power.Powered = false;
            cooking.StartCooking((maker, device), null);
            Assert.That(em.HasComponent<ActiveMicrowaveComponent>(maker), Is.False);
            power.NeedsPower = false;
            power.Powered = true;
            cooking.StartCooking((maker, device), null);
            var active = em.GetComponent<ActiveMicrowaveComponent>(maker);
            Assert.That(active.PortionedRecipe?.Recipe.Id, Is.EqualTo("RecipeBananaSplitIceCream"));
            Assert.That(active.TotalTime, Is.EqualTo(5f));
            Assert.That(power.Load, Is.EqualTo(300f));
        });
        await server.WaitRunTicks(server.Timing.TickRate * 4);
        await server.WaitAssertion(() => Assert.That(em.Deleted(glass), Is.False));
        await server.WaitRunTicks(server.Timing.TickRate * 2);
        await server.WaitAssertion(() =>
        {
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
            var microwave = em.SpawnEntity("KitchenMicrowave", map.GridCoords);
            var freezer = em.SpawnEntity("IceCreamMaker", map.GridCoords);
            var cooking = server.System<MicrowaveSystem>();
            uint Buns(EntityUid device) =>
                cooking.GetRecipe(device, new CookingIngredients(new() { ["FoodDoughCottonSlice"] = 1 }, new(), new()), 10)?.Count ?? 0;
            uint Scoops(EntityUid device, int quantity) =>
                cooking.GetRecipe(device, new CookingIngredients(
                    new() { ["DrinkGlass"] = 3, ["FoodSnackPistachios"] = 3 }, new(),
                    new() { ["IceCream"] = quantity }), 10)?.Count ?? 0;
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
