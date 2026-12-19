// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Server.Atmos.Components;
using Content.Server.Cargo.Systems;
using Content.Server.Clothing.Systems;
using Content.Server.DeviceLinking.Systems;
using Content.Server.Store.Components;
using Content.Shared.Armor;
using Content.Shared.Cargo.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Clothing.Components;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Destructible;
using Content.Shared.DeviceLinking;
using Content.Shared.DeviceNetwork.Components;
using Content.Shared.Foldable;
using Content.Shared.Hands;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Lube;
using Content.Shared.Medical.SuitSensors;
using Content.Shared.Mobs.Components;
using Content.Shared.Objectives.Components;
using Content.Shared.Paper;
using Content.Shared.Radio.Components;
using Content.Shared.Stacks;
using Content.Shared.Storage;
using Content.Shared.Storage.Components;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Store;
using Content.Shared.Throwing;
using Content.Shared.Tools.Components;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.AntagCovert;

[TestFixture]
public sealed class CovertEquipmentTest
{
    [Test]
    public async Task ScenePropsAreInertAndStampsLeaveOnlyForgedImpressions()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            EntityUid Spawn(string id) => em.SpawnAttachedTo(id, map.GridCoords);
            EntityUid[] Contents(EntityUid uid) => em.GetComponent<StorageComponent>(uid).Container.ContainedEntities.ToArray();
            var props = Contents(Spawn("ClothingBackpackDuffelSyndicateMurderSceneBundle"));
            Assert.That(props, Has.Length.EqualTo(13));
            var balloons = props.Where(uid => em.HasComponent<FoldableComponent>(uid)).ToArray();
            Assert.That(balloons, Has.Length.EqualTo(6));
            Assert.That(balloons.Select(uid => em.GetComponent<MetaDataComponent>(uid).EntityPrototype!.ID)
                .Distinct().Count(), Is.EqualTo(6));
            foreach (var balloon in balloons)
            {
                Assert.That(server.System<FoldableSystem>().IsFolded(balloon), Is.True);
                Assert.That(em.HasComponent<MobStateComponent>(balloon), Is.False);
                Assert.That(em.HasComponent<SuitSensorComponent>(balloon), Is.False);
            }

            var bags = props.Where(uid => em.HasComponent<StorageComponent>(uid)).ToArray();
            Assert.That(bags, Has.Length.EqualTo(2));
            foreach (var bag in bags)
            {
                var casings = Contents(bag);
                Assert.That(casings, Has.Length.EqualTo(12));
                Assert.That(casings.All(uid => em.GetComponent<CartridgeAmmoComponent>(uid).Spent), Is.True);
            }

            var solutions = server.System<SharedSolutionContainerSystem>();
            var buckets = props.Where(uid => em.GetComponent<MetaDataComponent>(uid).EntityPrototype!.ID == "RedPaintBucket");
            Assert.That(buckets.Count(), Is.EqualTo(2));
            foreach (var bucket in buckets)
            {
                Assert.That(solutions.GetTotalPrototypeQuantity(bucket, "Redpaint").Float(), Is.EqualTo(200f));
                Assert.That(solutions.GetTotalPrototypeQuantity(bucket, "Blood").Float(), Is.Zero);
            }

            var stamps = Contents(Spawn("BoxStampsFake"));
            Assert.That(stamps, Has.Length.EqualTo(10));
            var user = Spawn("MobHuman");
            foreach (var stamp in stamps)
            {
                Assert.That(em.HasComponent<StealTargetComponent>(stamp), Is.False);
                var ink = em.GetComponent<StampComponent>(stamp);
                Assert.That(ink.StampedName, Does.StartWith("pirate-forgery-"));
                Assert.That(ink.StampLargeIcon, Is.Null);
                var sheet = Spawn("Paper");
                em.EventBus.RaiseLocalEvent(sheet, new InteractUsingEvent(user, stamp, sheet, map.GridCoords));
                var impression = em.GetComponent<PaperComponent>(sheet).StampedBy.Single();
                Assert.That(impression.StampedName, Is.EqualTo(ink.StampedName));
            }
            Assert.That(stamps.Select(uid => em.GetComponent<StampComponent>(uid).StampState)
                .Distinct().Count(), Is.EqualTo(10));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ScrewdriverOpensOneHiddenSlotAndDestructionReleasesIt()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var hands = server.System<SharedHandsSystem>();
        EntityUid owner = default;
        EntityUid briefcase = default;
        EntityUid screwdriver = default;
        EntityUid Spawn(string id) => em.SpawnAttachedTo(id, map.GridCoords);
        void Use(EntityUid item)
        {
            em.EventBus.RaiseLocalEvent(briefcase, new InteractUsingEvent(owner, item, briefcase, map.GridCoords));
        }

        await server.WaitAssertion(() =>
        {
            owner = Spawn("MobHuman");
            briefcase = Spawn("BriefcaseBrownFake");
            screwdriver = Spawn("Screwdriver");
            Assert.That(server.System<SharedStorageSystem>().Insert(briefcase, Spawn("Paper"), out _), Is.True);
            Assert.That(em.GetComponent<ToolOpenableComponent>(briefcase).ShowExamine, Is.False);
            Assert.That(hands.TryPickup(owner, screwdriver), Is.True);
            Use(screwdriver);
        });
        await pair.RunSeconds(2);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<ToolOpenableComponent>(briefcase).IsOpen, Is.True);
            Assert.That(hands.TryDrop(owner, screwdriver), Is.True);
            var stash = em.GetComponent<SecretStashComponent>(briefcase).ItemContainer;
            var tray = Spawn("FoodTray");
            Assert.That(hands.TryPickup(owner, tray), Is.True);
            Use(tray);
            Assert.That(stash.ContainedEntity, Is.Null);
            Assert.That(hands.TryDrop(owner, tray), Is.True);
            var cane = Spawn("ADTWhiteCaneShotgun");
            Assert.That(hands.TryPickup(owner, cane), Is.True);
            Use(cane);
            Assert.That(stash.ContainedEntity, Is.EqualTo(cane));
            var stamp = Spawn("RubberStampCaptain");
            Assert.That(hands.TryPickup(owner, stamp), Is.True);
            Use(stamp);
            Assert.That(stash.ContainedEntity, Is.EqualTo(cane));
            Assert.That(em.GetComponent<StorageComponent>(briefcase).Container.ContainedEntities, Has.Count.EqualTo(1));
            Assert.That(server.System<SharedDestructibleSystem>().DestroyEntity(briefcase), Is.True);
            Assert.That(stash.ContainedEntity, Is.Null);
            Assert.That(em.GetComponent<TransformComponent>(cane).ParentUid, Is.Not.EqualTo(briefcase));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CaneHoldsThreeShellsAndThrownCardDealsOneStaminaHit()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            EntityUid Spawn(string id) => em.SpawnAttachedTo(id, map.GridCoords);
            var cane = Spawn("ADTWhiteCaneShotgun");
            var guns = server.System<SharedGunSystem>();
            Assert.That(guns.GetAmmoCount(cane), Is.EqualTo(3));
            var take = new TakeAmmoEvent(4, [], map.GridCoords, null);
            em.EventBus.RaiseLocalEvent(cane, take);
            Assert.That(take.Ammo, Has.Count.EqualTo(3));
            Assert.That(guns.GetAmmoCount(cane), Is.Zero);
            var ammo = em.GetComponent<BallisticAmmoProviderComponent>(cane);
            Assert.That(guns.TryBallisticInsert((cane, ammo), Spawn("ShellShotgun"), null), Is.True);
            Assert.That(guns.GetAmmoCount(cane), Is.EqualTo(1));

            var tray = Spawn("ADTAntagIronTray");
            var storage = server.System<SharedStorageSystem>();
            Assert.That(storage.CanInsert(tray, Spawn("FoodApple"), out _), Is.True);
            Assert.That(storage.CanInsert(tray, Spawn("Screwdriver"), out _), Is.False);
            Assert.That(em.GetComponent<MeleeWeaponComponent>(tray).Damage.DamageDict["Slash"].Float(), Is.EqualTo(8f));
            var trayDamage = em.GetComponent<DamageOtherOnHitComponent>(tray).Damage;
            Assert.That(trayDamage.DamageDict["Slash"].Float(), Is.EqualTo(20f));

            var card = Spawn("ADTGameAntagCard");
            Assert.That(em.GetComponent<MeleeWeaponComponent>(card).Damage.DamageDict["Slash"].Float(), Is.EqualTo(5f));
            var cardDamage = em.GetComponent<DamageOtherOnHitComponent>(card).Damage;
            Assert.That(cardDamage.DamageDict["Slash"].Float(), Is.EqualTo(10f));
            var target = Spawn("MobHuman");
            var stamina = server.System<SharedStaminaSystem>();
            var before = stamina.GetStaminaDamage(target);
            var hit = new ThrowDoHitEvent(card, target, em.EnsureComponent<ThrownItemComponent>(card));
            em.EventBus.RaiseLocalEvent(card, ref hit);
            Assert.That(stamina.GetStaminaDamage(target) - before,
                Is.EqualTo(35f * stamina.UniversalStaminaDamageModifier).Within(0.01f));
            Assert.That(em.EntityExists(card), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ChameleonEquipmentKeepsPhysicalProtectionAndRequiresRealKeys()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var bundle = em.SpawnAttachedTo("ClothingBackpackDuffelSyndicateChameleonEVABundle", map.GridCoords);
            var items = em.GetComponent<StorageComponent>(bundle).Container.ContainedEntities
                .ToDictionary(uid => em.GetComponent<MetaDataComponent>(uid).EntityPrototype!.ID);
            Assert.That(items.Keys, Is.EquivalentTo(new[]
            {
                "ClothingOuterHardsuitEVAChameleon", "ClothingHeadHelmetEVAChameleon", "ClothingMaskGas",
                "DoubleEmergencyOxygenTankFilled", "DoubleEmergencyNitrogenTankFilled", "DoubleEmergencyPlasmaTankFilled",
            }));

            var suit = items["ClothingOuterHardsuitEVAChameleon"];
            var helmet = items["ClothingHeadHelmetEVAChameleon"];
            var chameleon = server.System<ChameleonClothingSystem>();
            var originalArmor = em.HasComponent<ArmorComponent>(suit);
            chameleon.SetSelectedPrototype(suit, "ClothingOuterArmorBasic");
            chameleon.SetSelectedPrototype(helmet, "ClothingHeadHatBeret");
            Assert.That(em.GetComponent<ChameleonClothingComponent>(helmet).Default?.Id, Is.EqualTo("ClothingHeadHatBeret"));
            Assert.That(em.GetComponent<ChameleonClothingComponent>(suit).Default?.Id, Is.EqualTo("ClothingOuterArmorBasic"));
            Assert.That(em.HasComponent<ArmorComponent>(suit), Is.EqualTo(originalArmor));
            Assert.That(em.HasComponent<PressureProtectionComponent>(suit), Is.True);
            Assert.That(em.HasComponent<PressureProtectionComponent>(helmet), Is.True);

            var listing = server.ProtoMan.Index<ListingPrototype>("UplinkClothingHeadsetSyndicateInfiltrator");
            var headset = em.SpawnAttachedTo(listing.ProductEntity!.Value, map.GridCoords);
            var ui = server.System<SharedUserInterfaceSystem>();
            Assert.That(ui.TryGetUiState<ChameleonBoundUserInterfaceState>(headset, ChameleonUiKey.Key, out var state), Is.True);
            Assert.That(state!.SelectedId, Is.EqualTo("ClothingHeadsetGrey"));
            var keys = em.GetComponent<EncryptionKeyHolderComponent>(headset);
            Assert.That(keys.KeySlots, Is.EqualTo(6));
            Assert.That(keys.KeyContainer.ContainedEntities, Is.Empty);
            Assert.That(keys.Channels, Is.Empty);
            Assert.That(em.HasComponent<ChameleonClothingComponent>(headset), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SignallersOnlyReachLinkedDevicesWithinFiftyMetres()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var hands = server.System<SharedHandsSystem>();
            var links = server.System<DeviceLinkSystem>();
            var user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var button = em.SpawnAttachedTo("NetworkConfiguratorWithTrigger", map.GridCoords);
            var deadman = em.SpawnAttachedTo("DeadMansSignaler", map.GridCoords);
            Assert.That(em.HasComponent<NetworkConfiguratorComponent>(button), Is.True);

            EntityUid Receiver(bool linked)
            {
                var uid = em.SpawnAttachedTo("Paper", map.GridCoords);
                links.EnsureSinkPorts(uid, "Toggle");
                if (linked)
                {
                    Assert.That(links.ToggleLink(null, button, uid, "Pressed", "Toggle"), Is.True);
                    Assert.That(links.ToggleLink(null, deadman, uid, "Pressed", "Toggle"), Is.True);
                }
                return uid;
            }

            int Signals(EntityUid uid) => links.GetEffectiveInvokeCounter(em.GetComponent<DeviceLinkSinkComponent>(uid));
            var near = Receiver(true);
            var far = Receiver(true);
            var unrelated = Receiver(false);
            var transform = server.System<SharedTransformSystem>();
            transform.SetCoordinates(near, map.GridCoords.Offset(new Vector2(50, 0)));
            transform.SetCoordinates(far, map.GridCoords.Offset(new Vector2(51, 0)));

            Assert.That(hands.TryPickup(user, button), Is.True);
            em.EventBus.RaiseLocalEvent(button, new UseInHandEvent(user));
            Assert.That(Signals(near), Is.EqualTo(1));
            Assert.That(hands.TryDrop(user, button), Is.True);
            Assert.That(hands.TryPickup(user, deadman), Is.True);
            em.EventBus.RaiseLocalEvent(deadman, new UseInHandEvent(user));
            Assert.That(Signals(near), Is.EqualTo(1));
            Assert.That(hands.TryDrop(user, deadman), Is.True);
            Assert.That(Signals(near), Is.EqualTo(2));
            Assert.That(Signals(far), Is.Zero);
            Assert.That(Signals(unrelated), Is.Zero);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FakeMoneyCannotBeDepositedAndOnlySlipsTwentyTimes()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var cash = em.SpawnAttachedTo("SlipperySpesos", map.GridCoords);
            var user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var atm = em.SpawnAttachedTo("ATM", map.GridCoords);
            Assert.That(em.HasComponent<CashComponent>(cash), Is.False);
            Assert.That(em.HasComponent<CurrencyComponent>(cash), Is.False);
            Assert.That(em.HasComponent<StackComponent>(cash), Is.False);
            Assert.That(server.System<PricingSystem>().GetPrice(cash), Is.Zero);
            var deposit = new InteractUsingEvent(user, cash, atm, map.GridCoords);
            em.EventBus.RaiseLocalEvent(atm, deposit);
            Assert.That(deposit.Handled, Is.False);

            for (var i = 0; i <= 20; i++)
            {
                var pick = new BeforeGettingEquippedHandEvent(user);
                em.EventBus.RaiseLocalEvent(cash, ref pick);
                Assert.That(pick.Cancelled, Is.EqualTo(i < 20));
            }
            Assert.That(em.HasComponent<LubedComponent>(cash), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
