// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Linq;
using System.Numerics;
using Content.Server._Pirate.StationAi;
using Content.Shared._Pirate.MalfAI;
using Content.Shared._Pirate.StationAi;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.FixedPoint;
using Content.Shared.Silicons.StationAi;
using Content.Shared.Store;
using Content.Shared.Store.Components;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class StationAiProgramsTest
{
    [TestCase("AiRgbLighting", "ActionStationAiRgbLighting", 1, 30)]
    [TestCase("AiLightSynthesizer", "ActionStationAiLightSynthesizer", 1, 300)]
    [TestCase("AiBikeHorn", "ActionStationAiBikeHorn", 1, 60)]
    [TestCase("AiHolopointer", "ActionStationAiHoloPointer", 1, 15)]
    [TestCase("AiRepairNanites", "ActionStationAiRepairNanites", 2, 75)]
    [TestCase("AiEmergencySealant", "ActionStationAiEmergencySealant", 2, 300)]
    public async Task MemoryBuysEachActionOnlyOnce(string listing, string actionId, int price, int cooldown)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var core = em.SpawnEntity("PlayerStationAiEmpty", map.GridCoords);
            var brain = em.SpawnEntity("StationAiBrain", map.GridCoords);
            var containers = server.System<SharedContainerSystem>();
            Assert.That(containers.Insert(brain, containers.GetContainer(core, StationAiHolderComponent.Container)), Is.True);
            var store = em.GetComponent<StoreComponent>(brain);
            Assert.That(em.HasComponent<StationAiShopComponent>(brain), Is.True);
            Assert.That(store.Balance["AiMemory"], Is.EqualTo(FixedPoint2.New(3)));
            Assert.That(store.CurrencyWhitelist.Contains("CPU"), Is.False);

            void Buy(string id) => em.EventBus.RaiseLocalEvent(brain, new StoreBuyListingMessage(id) { Actor = brain });
            Buy(listing);
            Buy(listing);
            Assert.That(store.Balance["AiMemory"], Is.EqualTo(FixedPoint2.New(3 - price)));
            var actions = server.System<SharedActionsSystem>();
            var action = actions.GetActions(brain).Single(a => em.GetComponent<MetaDataComponent>(a.Owner).EntityPrototype?.ID == actionId);
            Assert.That(action.Comp.UseDelay, Is.EqualTo(TimeSpan.FromSeconds(cooldown)));
            if (price == 2)
            {
                Buy(listing == "AiEmergencySealant" ? "AiRepairNanites" : "AiEmergencySealant");
                Assert.That(store.Balance["AiMemory"], Is.EqualTo(FixedPoint2.New(1)));
            }

            // Conversion also removes purchased actions if the AI has already lost its core-only shop.
            em.RemoveComponent<StationAiShopComponent>(brain);
            server.System<StationAiShopSystem>().RemovePrograms(brain);
            Assert.That(actions.GetActions(brain).Any(a => a.Owner == action.Owner), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SealantNeedsAVisibleFloorOnTheCurrentDeck()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var other = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var core = em.SpawnEntity("PlayerStationAiEmpty", map.GridCoords);
            var brain = em.SpawnEntity("StationAiBrain", map.GridCoords);
            var containers = server.System<SharedContainerSystem>();
            Assert.That(containers.Insert(brain, containers.GetContainer(core, StationAiHolderComponent.Container)), Is.True);

            em.EventBus.RaiseLocalEvent(brain, new StoreBuyListingMessage("AiEmergencySealant") { Actor = brain });
            var action = server.System<SharedActionsSystem>().GetActions(brain)
                .Single(a => em.GetComponent<MetaDataComponent>(a.Owner).EntityPrototype?.ID == "ActionStationAiEmergencySealant");
            var seal = (StationAiSmokeActionEvent) em.GetComponent<WorldTargetActionComponent>(action.Owner).Event!;
            seal.Performer = brain;
            var count = em.Count<SmokeComponent>();
            seal.Target = other.GridCoords.Offset(new Vector2(0.5f));
            em.EventBus.RaiseLocalEvent(brain, seal);
            Assert.That(seal.Handled, Is.False);
            seal.Target = map.GridCoords.Offset(new Vector2(3, 0));
            em.EventBus.RaiseLocalEvent(brain, seal);
            Assert.That(seal.Handled, Is.False);
            Assert.That(em.Count<SmokeComponent>(), Is.EqualTo(count));
            seal.Target = map.GridCoords.Offset(new Vector2(0.5f));
            em.EventBus.RaiseLocalEvent(brain, seal);
            Assert.That(seal.Handled, Is.True);
            Assert.That(em.Count<SmokeComponent>(), Is.GreaterThan(count));
            em.EnsureComponent<MalfAiMarkerComponent>(brain);
            seal.Handled = false;
            em.EventBus.RaiseLocalEvent(brain, seal);
            Assert.That(seal.Handled, Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
