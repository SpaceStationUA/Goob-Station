// SPDX-License-Identifier: AGPL-3.0-or-later
using Content.Server._Pirate.Cargo;
using Content.Server.GameTicking;
using Content.Server.Storage.EntitySystems;
using Content.Shared.Cargo;
using Content.Shared.Mobs.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Cargo;

[TestFixture]
public sealed class CargoPackingErrorTest
{
    [Test]
    public async Task OneEligibleCrateSpawnsAnimalsOnFirstOpeningOnly()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        var ticker = server.System<GameTicker>();
        var storage = server.System<EntityStorageSystem>();

        await server.WaitAssertion(() =>
        {
            var station = em.SpawnAttachedTo(null, map.GridCoords);
            EntityUid Deliver(string product, string account)
            {
                var crate = em.SpawnAttachedTo(product, map.GridCoords);
                var order = new CargoOrderData(1, product, "crate", 100, 1, "User", "", account, 0);
                var delivery = new CargoDeliveryEvent(station, order, true);
                em.EventBus.RaiseLocalEvent(crate, ref delivery);
                return crate;
            }

            Assert.That(ticker.StartGameRule("PackingErrorLargeAnimals", out var rule), Is.True);
            if (!ticker.IsGameRuleActive(rule))
                Assert.That(ticker.StartGameRule(rule), Is.True); // Finish the event delay.
            Assert.That(em.HasComponent<CargoPackingErrorComponent>(Deliver("CrateGenericSteel", "Medical")), Is.False);
            Assert.That(em.HasComponent<CargoPackingErrorComponent>(Deliver("CrateMedicalSupplies", "Cargo")), Is.False);
            Assert.That(ticker.IsGameRuleActive(rule), Is.True);
            var crate = Deliver("CrateGenericSteel", "Cargo");
            var animals = em.GetComponent<CargoPackingErrorComponent>(crate).Animals.Count;
            Assert.That(animals, Is.InRange(1, 4));
            Assert.That(ticker.IsGameRuleActive(rule), Is.False);
            Assert.That(em.HasComponent<CargoPackingErrorComponent>(Deliver("CrateGenericSteel", "Cargo")), Is.False);
            var before = em.Count<MobStateComponent>();
            storage.OpenStorage(crate);
            Assert.That(em.Count<MobStateComponent>(), Is.EqualTo(before + animals));
            storage.CloseStorage(crate);
            storage.OpenStorage(crate);
            Assert.That(em.Count<MobStateComponent>(), Is.EqualTo(before + animals));
        });
        await pair.CleanReturnAsync();
    }
}
