// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Pirate.Server.DeepFryer;
using Content.Pirate.Shared.DeepFryer.Components;
using Content.Server.Power.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Power;
using Content.Shared.Storage;
using Content.Shared.Storage.Components;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Service;

[TestFixture]
public sealed class DeepFryerTest
{
    [Test]
    public async Task MixedOilRecipeAbsorptionAndSecondFry()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var storage = server.System<SharedEntityStorageSystem>();
        var system = server.System<DeepFryerSystem>();
        var solutions = server.System<SharedSolutionContainerSystem>();
        await server.WaitAssertion(() =>
        {
            var uid = em.SpawnEntity("KitchenDeepFryer", map.GridCoords);
            var fryer = em.GetComponent<DeepFryerComponent>(uid);
            var power = em.GetComponent<ApcPowerReceiverComponent>(uid);
            Assert.That(fryer.TimeToDeepFry, Is.EqualTo(TimeSpan.FromSeconds(20)));
            Assert.That(solutions.TryGetSolution(uid, "fryer", out var bath, out var liquid), Is.True);
            Assert.That(solutions.TryAddSolution(bath!.Value, new Solution("Water", 100)), Is.True);
            power.Powered = true;
            Assert.That(storage.TryCloseStorage(uid), Is.False);
            Assert.That(solutions.TryAddSolution(bath.Value, new Solution("OilOlive", 2)), Is.True);
            Assert.That(solutions.TryAddSolution(bath.Value, new Solution("Cornoil", 3)), Is.True);
            power.Powered = false;
            Assert.That(storage.TryCloseStorage(uid), Is.False);
            power.Powered = true;
            Assert.That(storage.TryCloseStorage(uid), Is.True);
            var potato = em.SpawnEntity("FoodPotato", map.GridCoords);
            Assert.That(storage.Insert(potato, uid), Is.True);
            system.Update(0);
            Assert.That(em.HasComponent<DeepFriedComponent>(potato), Is.False);

            fryer.FryFinishTime = TimeSpan.Zero;
            system.Update(0);
            var fries = em.GetComponent<EntityStorageComponent>(uid).Contents.ContainedEntities.Single();
            Assert.That(em.GetComponent<MetaDataComponent>(fries).EntityPrototype?.ID, Is.EqualTo("FoodMealFries"));
            Assert.That(em.HasComponent<DeepFriedComponent>(fries), Is.True);
            Assert.That(liquid!.Volume.Float(), Is.EqualTo(90f));
            Assert.That(liquid.GetTotalPrototypeQuantity("OilOlive").Float(), Is.Zero);
            Assert.That(liquid.GetTotalPrototypeQuantity("Cornoil").Float(), Is.Zero);
            Assert.That(solutions.GetTotalPrototypeQuantity(fries, "Water").Float(), Is.EqualTo(10f));

            fryer.FryFinishTime = TimeSpan.Zero;
            system.Update(0);
            Assert.That(em.IsQueuedForDeletion(fries), Is.True);
            Assert.That(em.EntityQuery<MetaDataComponent>().Any(meta => meta.EntityPrototype?.ID == "Ash"), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PowerLossStopsCookingAndNestedContentsStayIntact()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var storage = server.System<SharedEntityStorageSystem>();
        var system = server.System<DeepFryerSystem>();
        var solutions = server.System<SharedSolutionContainerSystem>();
        await server.WaitAssertion(() =>
        {
            var uid = em.SpawnEntity("KitchenDeepFryer", map.GridCoords);
            var fryer = em.GetComponent<DeepFryerComponent>(uid);
            var power = em.GetComponent<ApcPowerReceiverComponent>(uid);
            Assert.That(solutions.TryGetSolution(uid, "fryer", out var bath, out var liquid), Is.True);
            Assert.That(solutions.TryAddSolution(bath!.Value, new Solution("Cornoil", 120)), Is.True);
            power.Powered = true;
            Assert.That(storage.TryCloseStorage(uid), Is.True);
            var bag = em.SpawnEntity("ClothingBackpack", map.GridCoords);
            var pen = em.SpawnEntity("Pen", map.GridCoords);
            var wrench = em.SpawnEntity("Wrench", map.GridCoords);
            var contents = em.GetComponent<StorageComponent>(bag).Container;
            Assert.That(server.System<SharedContainerSystem>().Insert(pen, contents), Is.True);
            Assert.That(storage.Insert(bag, uid), Is.True);
            Assert.That(storage.Insert(wrench, uid), Is.True);
            fryer.FryFinishTime = TimeSpan.Zero;
            system.Update(0);
            Assert.That(em.HasComponent<EdibleComponent>(wrench), Is.True);
            Assert.That(solutions.GetTotalPrototypeQuantity(wrench, "Cornoil").Float(), Is.EqualTo(10f));
            Assert.That(em.HasComponent<DeepFriedComponent>(bag), Is.False);
            Assert.That(em.HasComponent<DeepFriedComponent>(pen), Is.False);
            Assert.That(contents.ContainedEntities, Does.Contain(pen));

            var outage = new PowerChangedEvent(false, 0);
            em.EventBus.RaiseLocalEvent(uid, ref outage);
            Assert.That(em.HasComponent<ActiveDeepFryerComponent>(uid), Is.False);
            system.Update(0);
            Assert.That(em.IsQueuedForDeletion(wrench), Is.False);
            Assert.That(liquid!.Volume.Float(), Is.EqualTo(110f));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DrainingTheClosedFryerStopsTheCycle()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        await server.WaitAssertion(() =>
        {
            var uid = em.SpawnEntity("KitchenDeepFryer", map.GridCoords);
            var storage = server.System<SharedEntityStorageSystem>();
            var solutions = server.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(uid, "fryer", out var bath), Is.True);
            Assert.That(solutions.TryAddSolution(bath!.Value, new Solution("Cornoil", 120)), Is.True);
            em.GetComponent<ApcPowerReceiverComponent>(uid).Powered = true;
            Assert.That(storage.TryCloseStorage(uid), Is.True);
            var potato = em.SpawnEntity("FoodPotato", map.GridCoords);
            Assert.That(storage.Insert(potato, uid), Is.True);
            solutions.RemoveAllSolution(bath.Value);
            em.GetComponent<DeepFryerComponent>(uid).FryFinishTime = TimeSpan.Zero;
            server.System<DeepFryerSystem>().Update(0);
            Assert.That(em.HasComponent<ActiveDeepFryerComponent>(uid), Is.False);
            Assert.That(em.HasComponent<DeepFriedComponent>(potato), Is.False);
            Assert.That(em.IsQueuedForDeletion(potato), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
