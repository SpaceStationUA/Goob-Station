// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Goobstation.Shared.ManifestListings;
using Content.Server.Store.Systems;
using Content.Shared._Pirate.Reputation;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Lube;
using Content.Shared.Mind;
using Content.Shared.Paper;
using Content.Shared.Roles;
using Content.Shared.Store;
using Content.Shared.Store.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.AntagCovert;

[TestFixture]
public sealed class CovertUplinkTest
{
    [Test]
    public async Task AgentListingsCheckTheStoreJobReputationPriceAndStockOnPurchase()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var stores = server.System<StoreSystem>();
            var reputation = server.System<ReputationSystem>();
            var minds = server.System<SharedMindSystem>();
            var roles = server.System<SharedRoleSystem>();

            (EntityUid Body, EntityUid Mind) Agent(string job)
            {
                var body = em.SpawnAttachedTo("MobHuman", map.GridCoords);
                var mind = minds.CreateMind(null);
                minds.TransferTo(mind.Owner, body, mind: mind.Comp);
                roles.MindAddJobRole(mind.Owner, silent: true, jobPrototype: job);
                roles.MindAddRole(mind.Owner, "MindRoleTraitor", silent: true);
                em.EnsureComponent<ContractsComponent>(mind.Owner);
                return (body, mind.Owner);
            }

            EntityUid Uplink(EntityUid? mind)
            {
                var uid = em.SpawnAttachedTo("UplinkImplant", map.GridCoords);
                var store = em.GetComponent<StoreComponent>(uid);
                store.AccountOwner = mind;
                store.Balance["Telecrystal"] = 200;
                stores.RefreshAllListings(store);
                if (mind != null)
                    reputation.SetStoreMind((uid, em.GetComponent<StoreContractsComponent>(uid)), mind);
                return uid;
            }

            void Purchase(EntityUid buyer, EntityUid uid, string id, int charge)
            {
                var store = em.GetComponent<StoreComponent>(uid);
                var listing = store.FullListingsCatalog.Single(l => l.ID == id);
                var before = store.Balance["Telecrystal"];
                var count = listing.PurchaseAmount;
                em.EventBus.RaiseLocalEvent(uid, new StoreBuyListingMessage(id) { Actor = buyer });
                Assert.That(store.Balance["Telecrystal"], Is.EqualTo(before - charge), id);
                Assert.That(listing.PurchaseAmount, Is.EqualTo(count + (charge > 0 ? 1 : 0)), id);
            }

            const string cane = "ADTuplinkCaneShotgun";
            const string eva = "UplinkChameleonEVABundle";
            const string stamps = "UplinkSyndicateBoxStampsFake";
            const string tray = "UplinkADTAntagIronTray";
            const string trigger = "UplinkNetworkConfiguratorWithTrigger";
            var (mime, mind) = Agent("Mime");
            var implant = Uplink(mind);
            var other = Uplink(mind);
            var unbound = Uplink(null);
            Purchase(mime, unbound, stamps, 0);
            em.RemoveComponent<StoreContractsComponent>(unbound);
            Purchase(mime, unbound, stamps, 0);

            var store = em.GetComponent<StoreComponent>(implant);
            var offers = stores.GetAvailableListings(mime, implant, store).Select(l => l.ID).ToArray();
            Assert.That(offers, Does.Contain(cane));
            Assert.That(offers, Does.Contain(tray));
            Assert.That(offers, Does.Not.Contain(trigger));
            Purchase(mime, implant, "UplinkSlipperySpesos", 5);
            var envelope = server.System<SharedHandsSystem>().EnumerateHeld(mime).Single();
            Assert.That(em.GetComponent<EnvelopeComponent>(envelope).State, Is.EqualTo(EnvelopeComponent.EnvelopeState.Sealed));
            Assert.That(server.System<ItemSlotsSystem>().TryGetSlot(envelope, "letter_slot", out var slot), Is.True);
            Assert.That(em.GetComponent<LubedComponent>(slot!.Item!.Value).SlipsLeft, Is.EqualTo(20));

            Purchase(mime, implant, trigger, 0);
            Purchase(mime, implant, tray, 10);
            Purchase(mime, implant, stamps, 8);
            Purchase(mime, implant, stamps, 0);
            Purchase(mime, other, stamps, 8);

            reputation.GiveMindReputation(mind, 19);
            Purchase(mime, implant, eva, 0);
            reputation.GiveMindReputation(mind, 1);
            Purchase(mime, implant, eva, 25);
            reputation.GiveMindReputation(mind, 19);
            Purchase(mime, implant, cane, 0);
            reputation.GiveMindReputation(mind, 1);
            // Another agent borrows the mime's uplink. The manifest records who
            // bought the cane, but only the mime's per-round stock is consumed.
            var (passenger, passengerMind) = Agent("Passenger");
            Purchase(passenger, implant, cane, 35);
            Purchase(mime, other, cane, 0);
            Assert.That(em.GetComponent<MindListingsComponent>(passengerMind)
                .Listings[implant.Id].Any(l => l.ID == cane), Is.True);
            Assert.That(em.GetComponent<MindListingsComponent>(mind)
                .Listings[implant.Id].Any(l => l.ID == cane), Is.False);
            reputation.GiveMindReputation(passengerMind, 40);
            Purchase(passenger, Uplink(passengerMind), cane, 35);
            Purchase(passenger, Uplink(passengerMind), cane, 0);

            var (engineer, engineerMind) = Agent("StationEngineer");
            var engineering = Uplink(engineerMind);
            reputation.GiveMindReputation(engineerMind, 40);
            Purchase(engineer, engineering, cane, 0);
            Purchase(engineer, engineering, tray, 0);
            Purchase(engineer, engineering, trigger, 10);
            Purchase(engineer, engineering, "UplinkMurderSceneBundle", 18);
            Purchase(engineer, engineering, "UplinkStorageBriefCase", 8);
            Purchase(engineer, engineering, "UplinkDeadMansSignaller", 8);
            Purchase(engineer, engineering, "UplinkClothingHeadsetSyndicateInfiltrator", 5);
            Purchase(engineer, engineering, "ADTUplinkGameAntagCard", 6);
        });
        await pair.CleanReturnAsync();
    }
}
