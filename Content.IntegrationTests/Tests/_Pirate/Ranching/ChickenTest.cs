// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable

using Content.Goobstation.Common.Ingestion;
using Content.Pirate.Shared.Ranching;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Ranching;

[TestFixture]
public sealed class ChickenTest
{
    [TestCase("MobChickKnight")]
    [TestCase("MobKnightHen")]
    [TestCase("MobKnightRooster")]
    [TestCase("MobWhiteHen")]
    public async Task RanchBirdsStartReadyToForage(string prototype)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var bird = em.SpawnAttachedTo(prototype, map.GridCoords);
            var hunger = em.GetComponent<HungerComponent>(bird);
            Assert.That(server.System<HungerSystem>().GetHungerThreshold(hunger), Is.EqualTo(HungerThreshold.Peckish));

            var ingestion = server.System<IngestionSystem>();
            foreach (var feed in new[] { "WheatBushel", "SteelWheatBushel", "RiceBushel", "FoodApple" })
            {
                var food = em.SpawnAttachedTo(feed, map.GridCoords);
                Assert.That(ingestion.CanIngest(bird, food), Is.True, feed);
                Assert.That(ingestion.CanConsume(bird, food), Is.True, feed);
            }

            var ageing = em.GetComponent<AnimalAgeingComponent>(bird);
            if (ageing.CurrentAgeState == AnimalAgeState.Adult)
            {
                var years = ageing.DeathYear - ageing.YearsOld;
                Assert.That(years * ageing.AgeTimeMin / ageing.YearsPerUpdate, Is.GreaterThanOrEqualTo(1200f));
            }
            else
                Assert.That(ageing.AgeTimeMax, Is.EqualTo(30f));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("MobWhiteHen", 20, null, "WhiteEgg")]
    [TestCase("MobWhiteHen", 55, null, "BrownEgg")]
    [TestCase("MobBrownHen", 20, null, "BrownEgg")]
    [TestCase("MobIxworthHen", 20, "SteelWheatBushel", "KnightEgg")]
    [TestCase("MobKnightHen", 20, null, "KnightEgg")]
    public async Task EggRecipeRespectsFoodAndBreedHappiness(string prototype, int happiness, string? feed, string expected)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        EntityUid hen = default;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            hen = em.SpawnAttachedTo(prototype, map.GridCoords);
            server.System<HungerSystem>().SetHunger(hen, 130);
            em.GetComponent<HappinessComponent>(hen).Current = happiness;
            if (feed != null)
            {
                var food = em.SpawnAttachedTo(feed, map.GridCoords);
                var eaten = new AfterEatingEvent(food);
                em.EventBus.RaiseLocalEvent(hen, ref eaten);
                em.DeleteEntity(food);
            }

            em.GetComponent<RanchingEggLayerComponent>(hen).NextGrowth = TimeSpan.Zero;
        });
        await pair.RunTicksSync(1);
        await server.WaitAssertion(() =>
        {
            var layer = server.EntMan.GetComponent<RanchingEggLayerComponent>(hen);
            Assert.That(layer.EggSpawn?.Id, Is.EqualTo(expected));
        });
        await pair.CleanReturnAsync();
    }
}
