// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Linq;
using Content.Client._Impstation.Uplink;
using Content.Client._Pirate.Store;
using Content.Goobstation.Client.Store.UI;
using Content.Goobstation.UIKit.UserInterface.Controls.NodeTree;
using Content.Client.Store.Ui;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Store.Systems;
using Content.Shared._Pirate.Reputation;
using Content.Shared.FixedPoint;
using Content.Shared.Input;
using Content.Shared.Mind;
using Content.Shared.Roles;
using Content.Shared.Store;
using Content.Shared.Store.Components;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Store;

[TestFixture]
public sealed class StoreCatalogTest : InteractionTest
{
    [Test]
    public async Task SyndicateUplinkShowsItsTelecrystalsAndListings()
    {
        var uplink = await SpawnTarget("BaseUplinkRadio350TC", PlayerCoords);
        await Pickup(uplink);
        await PressKey(ContentKeyFunctions.UseItemInHand);
        await RunTicks(10);
        await Client.WaitAssertion(() =>
        {
            var menu = GetWindow<UplinkMenu>();
            Assert.That(menu.Balance["Telecrystal"], Is.EqualTo(FixedPoint2.New(350)));
            Assert.That(menu.FindControl<BoxContainer>("CategoryListContainer").ChildCount, Is.Positive);
            Assert.That(menu.FindControl<BoxContainer>("StoreListingsContainer").ChildCount, Is.Positive);
        });
    }

    [Test]
    public async Task BorrowedUplinkTracksOwnerReputationAndSharedStock()
    {
        const string cane = "ADTuplinkCaneShotgun";
        var pen = ToServer(await SpawnTarget("Pen", PlayerCoords));
        var reputation = Server.System<ReputationSystem>();
        EntityUid owner = default;
        EntityUid mind = default;

        void BindStore(EntityUid uid)
        {
            var store = SEntMan.GetComponent<StoreComponent>(uid);
            store.AccountOwner = mind;
            store.Balance["Telecrystal"] = 100;
            reputation.SetStoreMind((uid, SEntMan.GetComponent<StoreContractsComponent>(uid)), mind);
        }

        await Server.WaitPost(() =>
        {
            var minds = Server.System<SharedMindSystem>();
            owner = SEntMan.SpawnEntity("MobHuman", ToServer(PlayerCoords));
            mind = minds.CreateMind(null).Owner;
            minds.TransferTo(mind, owner);
            Server.System<SharedRoleSystem>().MindAddJobRole(mind, silent: true, jobPrototype: "Passenger");
            // The test pool disables PVS. Keep the owner's contracts off the borrower's client.
            SEntMan.AddComponent(mind, new ContractsComponent { NetSyncEnabled = false });
            BindStore(pen);
            Server.System<StoreSystem>().ToggleUi(SPlayer, pen);
        });

        async Task AssertCatalog(bool briefcaseDisabled, bool evaDisabled, bool? caneAvailable = null)
        {
            await RunTicks(10);
            await Client.WaitAssertion(() =>
            {
                var uid = GetWindow<UplinkMenu>().Owner;
                var clientMind = CEntMan.GetComponent<StoreContractsComponent>(uid).Mind;
                Assert.That(CEntMan.HasComponent<ContractsComponent>(clientMind), Is.False);
                var catalog = (StoreUpdateState)Client.System<StoreCatalogSystem>().GetCatalog(uid)!;

                void AssertButton(string id, bool disabled)
                {
                    var item = catalog.Listings.Single(l => l.ID == id);
                    var listing = new UplinkMarketListing(item, "", "", item.CanBuyWith(catalog.Balance), uid);
                    Assert.That(listing.StoreItemBuyButton.Disabled, Is.EqualTo(disabled), id);
                }

                AssertButton("UplinkStorageBriefCase", briefcaseDisabled);
                AssertButton("UplinkChameleonEVABundle", evaDisabled);
                if (caneAvailable is {} available)
                    Assert.That(catalog.Listings.Any(l => l.ID == cane), Is.EqualTo(available), cane);
            });
        }

        await AssertCatalog(briefcaseDisabled: false, evaDisabled: true);
        await Server.WaitAssertion(() => Assert.That(reputation.GiveMindReputation(mind, 40), Is.True));
        await AssertCatalog(briefcaseDisabled: false, evaDisabled: false, caneAvailable: true);

        await Server.WaitPost(() =>
        {
            var implant = SEntMan.SpawnEntity("UplinkImplant", ToServer(PlayerCoords));
            BindStore(implant);
            SEntMan.EventBus.RaiseLocalEvent(implant, new StoreBuyListingMessage(cane) { Actor = owner });
        });
        await AssertCatalog(briefcaseDisabled: false, evaDisabled: false, caneAvailable: false);

        await Server.WaitPost(() =>
            reputation.SetStoreMind((pen, SEntMan.GetComponent<StoreContractsComponent>(pen)), null));
        await AssertCatalog(briefcaseDisabled: true, evaDisabled: true);
    }

    [Test]
    public async Task TreeStoreShowsNodesAndBalanceWhenOpenedByTheServer()
    {
        var store = ToServer(await SpawnTarget("PersonalAI", PlayerCoords));
        await Server.WaitPost(() =>
        {
            var component = SEntMan.GetComponent<StoreComponent>(store);
            component.Tree = "ChangelingEvolution";
            Server.System<StoreSystem>().ToggleUi(SPlayer, store, component);
        });
        await RunTicks(10);
        await Client.WaitAssertion(() =>
        {
            var menu = GetWindow<StoreTreeMenu>();
            Assert.That(menu.FindControl<NodeTreeView>("Tree").Children.OfType<NodeTreeButton>(), Is.Not.Empty);
            Assert.That(menu.FindControl<RichTextLabel>("BalanceLabel").Text, Is.Not.Null.And.Not.Empty);
        });
    }

    [Test]
    public async Task CatalogReachesTheOpenWindowWithoutEnteringEntityState()
    {
        await SpawnTarget("PersonalAI", PlayerCoords);
        var store = STarget!.Value;
        var stores = Server.System<StoreSystem>();
        var ui = Server.System<SharedUserInterfaceSystem>();
        const string currency = "SiliconMemory";
        var credit = new Dictionary<string, FixedPoint2> { [currency] = 1 };
        FixedPoint2 initial = default;

        await Server.WaitPost(() =>
        {
            initial = SEntMan.GetComponent<StoreComponent>(store).Balance[currency];
            stores.ToggleUi(SPlayer, store);
        });
        await RunTicks(10);
        await Client.WaitAssertion(() => Assert.That(GetWindow<StoreMenu>().Balance[currency], Is.EqualTo(initial)));

        await Server.WaitAssertion(() =>
        {
            Assert.That(stores.TryAddCurrency(credit, store), Is.True);
            Assert.That(ui.TryGetUiState<BoundUserInterfaceState>(store, StoreUiKey.Key, out _), Is.False);
        });
        await RunTicks(10);
        await Client.WaitAssertion(() => Assert.That(GetWindow<StoreMenu>().Balance[currency], Is.EqualTo(initial + 1)));

        await Server.WaitPost(() => stores.CloseUi(store));
        await RunTicks(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(stores.TryAddCurrency(credit, store), Is.True);
            Assert.That(ui.TryGetUiState<BoundUserInterfaceState>(store, StoreUiKey.Key, out _), Is.False);
            stores.ToggleUi(SPlayer, store);
        });
        await RunTicks(10);
        await Client.WaitAssertion(() => Assert.That(GetWindow<StoreMenu>().Balance[currency], Is.EqualTo(initial + 2)));

        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession, null));
        await RunTicks(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(stores.TryAddCurrency(credit, store), Is.True);
            Server.PlayerMan.SetAttachedEntity(ServerSession, SPlayer);
        });
        await RunTicks(10);
        await Client.WaitAssertion(() => Assert.That(GetWindow<StoreMenu>().Balance[currency], Is.EqualTo(initial + 3)));
    }
}
