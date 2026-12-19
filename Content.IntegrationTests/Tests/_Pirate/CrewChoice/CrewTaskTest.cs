// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Goobstation.Common.Ingestion;
using Content.Server._Pirate.CrewChoice;
using Content.Shared.Delivery;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mind;
using Content.Shared.Objectives.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.CrewChoice;

[TestFixture]
public sealed class CrewTaskTest
{
    [TestCase("RRCardMailOpen")]
    [TestCase("RRCardFoodApplePie")]
    [TestCase("RRCardChefsMeal")]
    public async Task OnlyTheSelectedTaskPaysAndOnlyOnce(string card)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var tasks = em.System<CrewTaskSystem>();
            var minds = em.System<SharedMindSystem>();
            var body = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var mind = minds.CreateMind(null, "Ada");
            minds.TransferTo(mind.Owner, body, mind: mind.Comp);
            var crew = em.AddComponent<CrewAssignmentComponent>(mind.Owner);
            crew.Station = map.GridCoords.EntityId;
            crew.Job = "Passenger";
            Assert.That(tasks.Accept(mind.Owner, "RRCardWar"), Is.False);
            Assert.That(tasks.Accept(mind.Owner, card));
            Assert.That(tasks.Accept(mind.Owner, card), Is.False);
            var objective = mind.Comp.Objectives.Single();
            float? Progress()
            {
                var progress = new ObjectiveGetProgressEvent(mind.Owner, mind.Comp);
                em.EventBus.RaiseLocalEvent(objective, ref progress);
                return progress.Progress;
            }

            int Rewards() => em.EntityQuery<MetaDataComponent>().Count(x => x.EntityPrototype?.ID == "SpaceCash10");
            var before = Rewards();
            void Open(EntityUid letter, string name)
            {
                var delivery = em.GetComponent<DeliveryComponent>(letter);
                delivery.RecipientName = name;
                delivery.IsLocked = false;
                var opened = new DeliveryOpenedEvent(body);
                em.EventBus.RaiseLocalEvent(letter, ref opened);
            }

            void Eat(EntityUid food)
            {
                var eat = new AfterEatingEvent(food);
                em.EventBus.RaiseLocalEvent(body, ref eat);
            }

            var pie = em.SpawnAttachedTo("FoodPieAppleSlice", map.GridCoords);
            var meal = em.SpawnAttachedTo("FoodBreadPlain", map.GridCoords);
            var first = em.SpawnAttachedTo("LetterDelivery", map.GridCoords);
            Eat(meal);
            Open(first, "Someone Else");
            Assert.That(Progress(), Is.Zero);
            Assert.That(Rewards(), Is.EqualTo(before));

            if (card == "RRCardMailOpen")
            {
                Eat(pie);
                Open(first, "Ada");
                Open(first, "Ada");
                Assert.That(Progress(), Is.EqualTo(0.5f));
                Open(em.SpawnAttachedTo("PackageDelivery", map.GridCoords), "Ada");
            }
            else if (card == "RRCardFoodApplePie")
                Eat(pie);
            else
            {
                var chef = em.SpawnAttachedTo("MobHuman", map.GridCoords);
                var chefMind = minds.CreateMind(null, "Chef");
                minds.TransferTo(chefMind.Owner, chef, mind: chefMind.Comp);
                var chefCrew = em.AddComponent<CrewAssignmentComponent>(chefMind.Owner);
                chefCrew.Job = "Chef";
                chefCrew.Station = crew.Station;
                Assert.That(em.System<SharedHandsSystem>().TryPickupAnyHand(chef, meal));
                Eat(meal);
            }

            Assert.That(Progress(), Is.EqualTo(1f));
            Eat(meal);
            Eat(pie);
            Open(em.SpawnAttachedTo("LetterDelivery", map.GridCoords), "Ada");
            Assert.That(Rewards(), Is.EqualTo(before + 1));
        });
        await pair.CleanReturnAsync();
    }
}
