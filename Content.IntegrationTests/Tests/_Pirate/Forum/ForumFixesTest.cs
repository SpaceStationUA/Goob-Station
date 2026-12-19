// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Client.Lobby;
using Content.Goobstation.Shared.Clothing.Components;
using Content.Server._Pirate.Cargo.Components;
using Content.Server.Cargo.Systems;
using Content.Server.Store.Systems;
using Content.Shared._Funkystation.Clothing.Components;
using Content.Shared._Starlight.VentCrawling;
using Content.Shared.Atmos.Components;
using Content.Shared.Body.Components;
using Content.Shared.Cargo.Components;
using Content.Shared.Cargo.Events;
using Content.Shared.Damage.Components;
using Content.Shared.Eye.Blinding.Components;
using Content.Shared.Flash.Components;
using Content.Shared.IdentityManagement.Components;
using Content.Shared.Inventory;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Mobs.Systems;
using Content.Shared.Preferences.Loadouts;
using Content.Shared.Stacks;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Store.Components;
using Robust.Client.GameStates;
using Robust.Client.Timing;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.Forum;

[TestFixture]
public sealed class ForumFixesTest
{
    [Test]
    public async Task ReplicatingTotalDamageBeforeBodyPartsKeepsPatientAlive()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var (server, client) = pair;
        var map = await pair.CreateTestMap();
        EntityUid patient = default;
        await server.WaitPost(() => patient = server.EntMan.SpawnAttachedTo("MobHuman", map.GridCoords));
        await pair.RunTicksSync(5);
        var uid = pair.ToClientUid(patient);
        await client.WaitAssertion(() =>
        {
            var em = client.EntMan;
            var body = em.GetComponent<BodyComponent>(uid);
            var damage = em.GetComponent<DamageableComponent>(uid);
            using var guard = client.ResolveDependency<IClientGameTiming>().StartStateApplicationArea();
            client.ResolveDependency<IClientGameStateManager>().DetachImmediate(
                [em.GetNetEntity(body.RootContainer.ContainedEntity!.Value)]);
            Assert.That(body.RootContainer.ContainedEntity, Is.Null);

            // Non-vital injuries can put the total over the death threshold.
            var state = new DamageableComponentState(new() { ["Shock"] = 221 },
                damage.DamageContainerID, damage.DamageModifierSetId, damage.HealthBarThreshold);
            var message = new ComponentHandleState(state, null);
            em.EventBus.RaiseComponentEvent(uid, damage, ref message);
            Assert.That(damage.TotalDamage.Float(), Is.EqualTo(221));
            Assert.That(client.System<MobStateSystem>().IsAlive(uid), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PersonalUniformPreviewsBeforeSavedJobUniform()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            var dummy = client.EntMan.SpawnEntity("MobHumanDummy", MapCoordinates.Nullspace);
            var loadout = new RoleLoadout("JobBartender");
            loadout.SelectedLoadouts["BartenderJumpsuit"] = [new Loadout { Prototype = "BartenderJumpsuit" }];
            loadout.SelectedLoadouts["PirateEEGenericUniform"] = [new Loadout { Prototype = "LoadoutUniformJumpsuitTshirtJeans" }];
            var lobby = client.ResolveDependency<IUserInterfaceManager>().GetUIController<LobbyUIController>();
            lobby.GiveDummyLoadout(dummy, loadout);
            Assert.That(client.System<InventorySystem>().TryGetSlotEntity(dummy, "jumpsuit", out var uniform), Is.True);
            Assert.That(client.EntMan.GetComponent<MetaDataComponent>(uniform!.Value).EntityPrototype?.ID,
                Is.EqualTo("ClothingUniformJumpsuitTshirtJeans"));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OuroborosReleasesOneSwarm()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitPost(() => server.EntMan.SpawnAttachedTo("BulletOuroboros", map.GridCoords));
        await pair.RunSeconds(3);
        await server.WaitAssertion(() =>
        {
            var bees = server.EntMan.EntityQuery<MetaDataComponent>().Count(meta => meta.EntityPrototype?.ID == "MobAngryBeeWeak");
            Assert.That(bees, Is.EqualTo(4));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LeavingPvsKeepsStorageLayoutAndMaskStyle()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var (server, client) = pair;
        var map = await pair.CreateTestMap();
        var location = new ItemStorageLocation(Angle.Zero, new Vector2i(2, 0));
        EntityUid kit = default, pill = default, mask = default;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            kit = em.SpawnAttachedTo("Medkit", map.GridCoords);
            pill = em.SpawnAttachedTo("Pill", map.GridCoords);
            Assert.That(server.System<SharedStorageSystem>().InsertAt(kit, pill, location, out _), Is.True);
            var wearer = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            mask = em.SpawnAttachedTo("ClothingMaskGas", map.GridCoords);
            Assert.That(server.System<InventorySystem>().TryEquip(wearer, mask, "mask"), Is.True);
        });
        await pair.RunTicksSync(5);
        await server.WaitPost(() =>
        {
            var style = server.EntMan.GetComponent<AltClothingLayerComponent>(mask);
            style.AltStyle = true;
            server.EntMan.Dirty(mask, style);
        });
        await pair.RunTicksSync(5);
        var clientKit = pair.ToClientUid(kit);
        var clientPill = pair.ToClientUid(pill);
        var clientMask = pair.ToClientUid(mask);
        await client.WaitAssertion(() =>
        {
            var em = client.EntMan;
            var storage = em.GetComponent<StorageComponent>(clientKit);
            var style = em.GetComponent<AltClothingLayerComponent>(clientMask);
            Assert.That(storage.Container.Contains(clientPill), Is.True);
            Assert.That(style.AltStyle, Is.True);
            using var guard = client.ResolveDependency<IClientGameTiming>().StartStateApplicationArea();
            client.ResolveDependency<IClientGameStateManager>().DetachImmediate(
                [em.GetNetEntity(clientPill), em.GetNetEntity(clientMask)]);
            Assert.That(storage.Container.Contains(clientPill), Is.False);
            Assert.That(storage.StoredItems[clientPill], Is.EqualTo(location));
            Assert.That(style.AltStyle, Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task VentCrawlingStaysOnTheSamePipeLayer()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            pair.Server.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
            var start = map.GridCoords.Offset(new Vector2(0.5f));
            var next = start.Offset(Vector2.UnitX);
            var tube = em.SpawnAttachedTo("GasPipeFourwayAlt1", start);
            var primary = em.SpawnAttachedTo("GasPipeFourway", next);
            var vents = pair.Server.System<SharedVentTubeSystem>();
            Assert.That(vents.NextTubeFor(tube, Direction.East), Is.Null);
            var secondary = em.SpawnAttachedTo("GasPipeFourwayAlt1", next);
            Assert.That(vents.NextTubeFor(tube, Direction.East), Is.EqualTo(secondary));
            Assert.That(vents.NextTubeFor(primary, Direction.West), Is.Null);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("ClothingMaskWeldingGas", false)]
    [TestCase("ClothingEyesGlassesWelding", true)]
    public async Task WeldingVisorOnlyTogglesEyeProtection(string prototype, bool startsLowered)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var visor = em.SpawnAttachedTo(prototype, map.GridCoords);
            var toggle = pair.Server.System<ItemToggleSystem>();
            CheckVisor(startsLowered);
            Assert.That(toggle.Toggle(visor), Is.True);
            CheckVisor(!startsLowered);
            Assert.That(toggle.Toggle(visor), Is.True);
            CheckVisor(startsLowered);

            void CheckVisor(bool lowered)
            {
                Assert.That(em.HasComponent<EyeProtectionComponent>(visor), Is.EqualTo(lowered));
                Assert.That(em.HasComponent<FlashImmunityComponent>(visor), Is.EqualTo(lowered));
                Assert.That(em.HasComponent<WeldingMaskOverlayComponent>(visor), Is.EqualTo(lowered));
                if (prototype == "ClothingMaskWeldingGas")
                {
                    Assert.That(em.HasComponent<BreathToolComponent>(visor), Is.True);
                    Assert.That(em.HasComponent<IdentityBlockerComponent>(visor), Is.True);
                }
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SecLinkAcceptsUtilityTokenWithoutContainers()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var radio = em.SpawnAttachedTo("BaseSeclinkRadio", map.GridCoords);
            var token = em.SpawnAttachedTo("UtilityToken1", map.GridCoords);
            var insert = new CurrencyInsertAttemptEvent(user, radio, token, em.GetComponent<StoreComponent>(radio));
            em.EventBus.RaiseLocalEvent(radio, insert);
            Assert.That(insert.Cancelled, Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OnlyPirateGridPaysCashWithoutStationAccount()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            pair.Server.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
            var coords = map.GridCoords.Offset(new Vector2(0.5f));
            em.SpawnAttachedTo("CargoPalletSell", coords);
            var console = em.SpawnAttachedTo("ComputerPalletConsole", coords.Offset(Vector2.UnitX));
            var item = em.SpawnAttachedTo("IngotGold", coords);
            var pricing = pair.Server.System<PricingSystem>();
            var value = (int) pricing.GetPrice(item);
            Assert.That(value, Is.Positive);

            em.EventBus.RaiseLocalEvent(console, new CargoPalletSellMessage());
            Assert.That(em.EntityExists(item), Is.True);

            em.EnsureComponent<PiratePalletSalesComponent>(map.Grid.Owner);
            em.EventBus.RaiseLocalEvent(console, new CargoPalletSellMessage());
            Assert.That(em.EntityExists(item), Is.False);
            var cash = em.AllEntities<CashComponent>().Single().Owner;
            var stacks = pair.Server.System<SharedStackSystem>();
            Assert.That(stacks.GetCount(cash), Is.EqualTo(value));

            em.EventBus.RaiseLocalEvent(console, new CargoPalletSellMessage());
            Assert.That(em.AllEntities<CashComponent>().Single().Owner, Is.EqualTo(cash));
            Assert.That(stacks.GetCount(cash), Is.EqualTo(value));
        });
        await pair.CleanReturnAsync();
    }
}
