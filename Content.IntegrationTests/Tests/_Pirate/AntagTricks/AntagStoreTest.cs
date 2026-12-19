// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Linq;
using Content.Server.Store.Systems;
using Content.Shared._Pirate.Reputation;
using Content.Shared.Mind;
using Content.Shared.Roles;
using Content.Shared.Store;
using Content.Shared.Store.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Pirate.AntagTricks;

[TestFixture]
public sealed class AntagStoreTest
{
    internal static (EntityUid User, EntityUid Mind) Agent(IEntityManager em, EntityCoordinates coords, string job)
    {
        var user = em.SpawnAttachedTo("MobHuman", coords);
        var minds = em.System<SharedMindSystem>();
        var mind = minds.CreateMind(null);
        minds.TransferTo(mind.Owner, user, mind: mind.Comp);
        var roles = em.System<SharedRoleSystem>();
        roles.MindAddJobRole(mind.Owner, silent: true, jobPrototype: job);
        roles.MindAddRole(mind.Owner, "MindRoleTraitor", silent: true);
        em.EnsureComponent<ContractsComponent>(mind.Owner);
        return (user, mind.Owner);
    }

    [Test]
    public async Task PurchasesRequireAgentStoreReputationAndDepartment()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        await server.WaitAssertion(() =>
        {
            var rep = server.System<ReputationSystem>();
            var stores = server.System<StoreSystem>();
            var (passenger, passengerMind) = Agent(em, map.GridCoords, "Passenger");
            var (cargo, cargoMind) = Agent(em, map.GridCoords, "CargoTechnician");
            var implant = em.SpawnEntity("UplinkImplant", map.GridCoords);
            var contracts = em.GetComponent<StoreContractsComponent>(implant);
            var store = em.GetComponent<StoreComponent>(implant);
            var radio = em.SpawnEntity("BaseUplinkRadio", map.GridCoords);
            var radioStore = em.GetComponent<StoreComponent>(radio);
            var arena = em.SpawnEntity("SusTraitorUplinkImplant", map.GridCoords);
            var arenaStore = em.GetComponent<StoreComponent>(arena);
            store.Balance["Telecrystal"] = radioStore.Balance["Telecrystal"] = 300;

            void Buy(EntityUid shop, EntityUid buyer, string id) =>
                em.EventBus.RaiseLocalEvent(shop, new StoreBuyListingMessage(id) { Actor = buyer });

            void Check(string listingId, string product, int price, int tier, bool limited = false)
            {
                var item = store.FullListingsCatalog.Single(l => l.ID == listingId);
                Assert.That(item.ProductEntity?.Id, Is.EqualTo(product));
                Assert.That(item.Reputation, Is.EqualTo(tier));
                Assert.That(stores.GetAvailableListings(cargo, arena, arenaStore).Any(l => l.ID == listingId), Is.False);
                Buy(radio, cargo, listingId);
                Assert.That((int) radioStore.Balance["Telecrystal"], Is.EqualTo(300));

                var before = store.Balance["Telecrystal"];
                rep.SetStoreMind((implant, contracts), null);
                Buy(implant, cargo, listingId);
                Assert.That(store.Balance["Telecrystal"], Is.EqualTo(before));
                rep.SetStoreMind((implant, contracts), cargoMind);
                if (tier > 0)
                {
                    rep.GiveMindReputation(cargoMind, tier - 1 - rep.GetMindReputation(cargoMind)!.Value);
                    Buy(implant, cargo, listingId);
                    Assert.That(store.Balance["Telecrystal"], Is.EqualTo(before));
                    rep.GiveMindReputation(cargoMind, 1);
                }

                Buy(implant, cargo, listingId);
                Assert.That(item.PurchaseAmount, Is.EqualTo(1), listingId);
                Assert.That(store.Balance["Telecrystal"], Is.EqualTo(before - price));
                if (limited)
                {
                    Buy(implant, cargo, listingId);
                    Assert.That(store.Balance["Telecrystal"], Is.EqualTo(before - price));
                }
            }

            Check("UplinkCodespeakManual", "DeluxeCodespeakManual", 15, 0);
            Check("UplinkTravelCamera", "TravelCamera", 12, 20);
            Check("UplinkAnimalFriendsKit", "AnimalFriendsKit", 25, 20, true);
            rep.GiveMindReputation(passengerMind, 100);
            rep.SetStoreMind((implant, contracts), passengerMind);
            Buy(implant, passenger, "UplinkPirateCounterfeitSeal");
            Assert.That((int) store.Balance["Telecrystal"], Is.EqualTo(248));
            Check("UplinkPirateCounterfeitSeal", "PirateCounterfeitSeal", 12, 20);
            Check("ADTUplinkSyndieSyndiHoloprojectorField", "ADTSyndiHoloprojectorField", 25, 40);
            Check("UplinkGorillaGrenade", "ApeGrenade", 25, 40);
            Check("UplinkSyndicateDisruptor", "SyndicateDisruptor", 35, 60, true);
        });
        await pair.CleanReturnAsync();
    }
}
