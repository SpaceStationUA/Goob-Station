// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Goobstation.Shared.SetSelector;
using Content.Pirate.Shared.Spy;
using Content.Server._Pirate.Botany;
using Content.Server.Atmos.Piping.Unary.EntitySystems;
using Content.Server.Atmos.Portable;
using Content.Server.GameTicking;
using Content.Server.Ghost.Roles.Components;
using Content.Server.Mind;
using Content.Server.Resist;
using Content.Server.Spawners.Components;
using Content.Shared._DV.Psionics.Components.PsionicPowers;
using Content.Shared._Pirate.Spy;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Piping.Unary.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Implants.Components;
using Content.Shared.Interaction;
using Content.Shared.PDA;
using Content.Shared.PDA.Ringer;
using Content.Shared.Roles;
using Content.Shared.Storage;
using Content.Shared.Strip.Components;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class SpyAndVisitorTest
{
    [Test]
    public async Task SpyBoardRejectsConcurrentAndExpiredScans()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        EntityUid id = default;
        await server.WaitAssertion(() =>
        {
            Assert.That(server.System<GameTicker>().StartGameRule("SpyRuleRoundstart", out var rule), Is.True);
            id = rule;
        });
        await pair.RunTicksSync(2);
        await server.WaitAssertion(() =>
        {
            var board = server.EntMan.GetComponent<SpyRuleComponent>(id);
            Assert.That(board.RefreshTime, Is.EqualTo(TimeSpan.FromMinutes(12)));
            Assert.That(board.CurrentBounties, Is.Not.Empty);
            var entry = board.CurrentBounties.Values.First();
            Assert.That(entry.Reward, Is.Not.Empty);
            var generation = board.Generation;
            var now = board.NextRefresh - TimeSpan.FromSeconds(1);
            Assert.That(board.TryClaim(entry.BountyProto, generation, now), Is.True);
            Assert.That(board.TryClaim(entry.BountyProto, generation, now), Is.False);

            // Even if a repeatable contract reappears, an in-flight scan belonged to the old board.
            board.BeginRefresh(board.NextRefresh);
            board.CurrentBounties.Add(entry.BountyProto, entry);
            Assert.That(board.TryClaim(entry.BountyProto, generation, now + TimeSpan.FromSeconds(2)), Is.False);
            Assert.That(board.TryClaim(entry.BountyProto, board.Generation, board.NextRefresh), Is.False);
            Assert.That(board.TryClaim(entry.BountyProto, board.Generation, now + TimeSpan.FromSeconds(2)), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SpyBoardOffersAgentGearAndRedeemsOnlyTheEarnedListing()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        EntityUid rule = default;
        await server.WaitAssertion(() =>
        {
            Assert.That(server.System<GameTicker>().StartGameRule("SpyRuleRoundstart", out rule), Is.True);
        });
        await pair.RunTicksSync(2);

        await server.WaitAssertion(() =>
        {
            const string guitar = "UplinkShredder";
            const string belt = "UplinkIntercontinentalChampionBelt";
            var board = em.GetComponent<SpyRuleComponent>(rule);
            Assert.That(board.LootPool[SpyBountyDifficulty.Easy].Keys, Is.SupersetOf(new[]
            {
                "ADTUplinkGameAntagCard", "UplinkPirateCounterfeitSeal", "UplinkClothingShoesColorWhiteSilent",
                "UplinkCryptobiolinPill", "UplinkCryptobiolinBeaker", "SpyAmmunition",
            }));
            Assert.That(board.LootPool[SpyBountyDifficulty.Medium].Keys, Is.SupersetOf(new[]
            {
                guitar, belt, "ADTuplinkCaneShotgun", "UplinkGorillaGrenade", "uplinkBriefcaseGun",
            }));

            var rewards = board.LootPool.Values.SelectMany(pool => pool.Keys).ToArray();
            Assert.That(board.AdditionalListings.Select(id => id.Id), Is.SubsetOf(rewards));
            Assert.That(rewards, Does.Not.Contain("uplinkGatfruitSeeds").And.Not.Contain("UplinkSnackBox"));
            var ammo = server.ProtoMan.Index<SpyRewardPrototype>("SpyAmmunition").RewardSelection;
            Assert.That(ammo.Select(id => id.Id), Is.SupersetOf(new[]
            {
                "UplinkSpyBoxSpeedLoaderMagnumAP", "UplinkMagazineM7S", "UplinkCaselessRifleMag",
            }));
            Assert.That(rewards, Does.Not.Contain("UplinkMagazineM7S"));

            var user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var pda = em.SpawnAttachedTo("PassengerPDA", map.GridCoords);
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(user, pda), Is.True);
            var uplink = em.AddComponent<SpyUplinkComponent>(pda);
            uplink.Rule = rule;
            uplink.Unlocked = true;
            uplink.AvailableRewards.Add(guitar);
            const SpyUplinkUiKey key = SpyUplinkUiKey.Key;
            server.System<SharedUserInterfaceSystem>().OpenUi(pda, key, user);
            void Collect(string id) => em.EventBus.RaiseLocalEvent(pda,
                new SpyRewardSelectedMessage(guitar, id) { Actor = user, UiKey = key });

            Collect(belt);
            Assert.That(uplink.AvailableRewards, Does.Contain(guitar));
            Collect(guitar);
            Assert.That(uplink.AvailableRewards, Is.Empty);
            Assert.That(server.System<SharedHandsSystem>().EnumerateHeld(user)
                .Select(item => em.GetComponent<MetaDataComponent>(item).EntityPrototype?.ID), Does.Contain("WeaponShredder"));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("ClothingHandsGlovesColorYellow", "ClothingHandsGlovesColorYellow")]
    [TestCase("ClothingHandsGlovesSecurity", "ClothingHandsGlovesSecurityBlue")]
    [TestCase("ClothingBeltSecurity", "ClothingBeltSecurityFilled")]
    [TestCase("ClothingBeltSecurity", "ClothingBeltSecurityWebbingFilled")]
    [TestCase("ClothingBeltSecurity", "ClothingBeltCorporateJudoFilled")]
    [TestCase("FreezerHeater", "GasThermoMachineFreezer")]
    [TestCase("FreezerHeater", "GasThermoMachineHeater")]
    public async Task TwoSpiesScanningDifferentCopiesOnlyEarnOneReward(string bountyId, string targetId)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        EntityUid ruleId = default;
        await server.WaitAssertion(() =>
        {
            Assert.That(server.System<GameTicker>().StartGameRule("SpyRuleRoundstart", out ruleId), Is.True);
        });
        await pair.RunTicksSync(2);

        var devices = new List<(EntityUid User, EntityUid Pda, EntityUid Target)>();
        await server.WaitAssertion(() =>
        {
            var board = em.GetComponent<SpyRuleComponent>(ruleId);
            board.BeginRefresh(server.Timing.CurTime);
            board.CurrentBounties.Add(bountyId, new SpyBounty(bountyId, bountyId, string.Empty,
                new SpriteSpecifier.EntityPrototype(targetId), "SpyAmmunition"));
            board.Targets.Add(bountyId, []);
            var minds = server.System<MindSystem>();
            var roles = server.System<SharedRoleSystem>();

            foreach (var offset in new[] { -0.4f, 0.4f })
            {
                var spy = em.SpawnAttachedTo("MobHuman", map.GridCoords.Offset(new Vector2(offset, 0)));
                var mind = minds.CreateMind(null);
                minds.TransferTo(mind, spy);
                roles.MindAddRole(mind, "MindRoleSpy", silent: true);
                Assert.That(roles.MindHasRole<SpyRoleComponent>(mind, out var role), Is.True);
                role!.Value.Comp2.Rule = ruleId;

                var pda = em.SpawnAttachedTo("PassengerPDA", map.GridCoords);
                Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(spy, pda), Is.True);
                var uplink = em.AddComponent<SpyUplinkComponent>(pda);
                uplink.Rule = ruleId;
                uplink.OwnerMind = mind;
                uplink.Unlocked = true;
                var target = em.SpawnAttachedTo(targetId, map.GridCoords);
                board.Targets[bountyId].Add(target);
                devices.Add((spy, pda, target));
                server.System<SharedInteractionSystem>().InteractUsing(spy, pda, target, map.GridCoords);
                Assert.That(em.HasComponent<ActiveScannerComponent>(pda), Is.True);
            }
        });
        await pair.RunSeconds(9); // Medium bounties take six seconds plus the two-second fade.
        await server.WaitAssertion(() =>
        {
            Assert.That(devices.Count(d => em.EntityExists(d.Target)), Is.EqualTo(1));
            var winner = devices.Single(d => !em.EntityExists(d.Target));
            var uplink = em.GetComponent<SpyUplinkComponent>(winner.Pda);
            Assert.That(uplink.AvailableRewards, Is.EqualTo(new[] { "SpyAmmunition" }));
            var loser = devices.Single(d => d != winner);
            Assert.That(em.GetComponent<SpyUplinkComponent>(loser.Pda).AvailableRewards, Is.Empty);

            var ui = server.System<SharedUserInterfaceSystem>();
            const SpyUplinkUiKey key = SpyUplinkUiKey.Key;
            ui.OpenUi(winner.Pda, key, winner.User);
            void Collect(string id) => em.EventBus.RaiseLocalEvent(winner.Pda,
                new SpyRewardSelectedMessage("SpyAmmunition", id) { Actor = winner.User, UiKey = key });
            Collect("UplinkSpyFedora");
            Assert.That(uplink.AvailableRewards, Has.Count.EqualTo(1));

            // The UI may still be open for a tick after the PDA changes hands.
            var hands = server.System<SharedHandsSystem>();
            Assert.That(hands.TryDrop(winner.User, winner.Pda), Is.True);
            Assert.That(hands.TryPickupAnyHand(loser.User, winner.Pda), Is.True);
            Collect("UplinkSpyBoxMagazineSmart");
            Assert.That(uplink.AvailableRewards, Has.Count.EqualTo(1));
            Assert.That(hands.TryDrop(loser.User, winner.Pda), Is.True);
            Assert.That(hands.TryPickupAnyHand(winner.User, winner.Pda), Is.True);
            ui.OpenUi(winner.Pda, key, winner.User);

            uplink.OwnerMind = null;
            em.AddComponent<ActiveScannerComponent>(winner.Pda);
            Collect("UplinkSpyBoxMagazineSmart");
            Collect("UplinkSpyBoxMagazineSmart");
            Assert.That(uplink.AvailableRewards, Is.Empty);
            Assert.That(em.EntityQuery<MetaDataComponent>()
                .Count(m => m.EntityPrototype?.ID == "BoxMagazineSmartSpy"), Is.EqualTo(1));
        });
        await pair.RunTicksSync(2);
        await server.WaitAssertion(() =>
        {
            foreach (var device in devices)
                Assert.That(em.HasComponent<ActiveScannerComponent>(device.Pda), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("HeadOfSecurityMeleeCase", "WeaponSecHeadSword", "Justice")]
    [TestCase("HeadOfSecurityGunCase", "WeaponEnergyGunLawbringer", "WeaponEnergyGunLawbringer")]
    public async Task SpyCanScanEquipmentIssuedFromAnIndexedCase(string caseId, string bountyId, string equipmentId)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        EntityUid ruleId = default, spy = default, pda = default, issued = default, copy = default;
        Note[] code = [Note.C, Note.D, Note.E, Note.G, Note.A, Note.C];
        await server.WaitAssertion(() =>
        {
            Assert.That(server.System<GameTicker>().StartGameRule("SpyRuleRoundstart", out ruleId), Is.True);
        });
        await pair.RunTicksSync(2);

        void SetRingtone() => em.EventBus.RaiseLocalEvent(pda,
            new RingerSetRingtoneMessage(code) { Actor = spy, UiKey = RingerUiKey.Key });

        await server.WaitAssertion(() =>
        {
            spy = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var minds = server.System<MindSystem>();
            var mind = minds.CreateMind(null);
            minds.TransferTo(mind, spy);
            var roles = server.System<SharedRoleSystem>();
            roles.MindAddRole(mind, "MindRoleSpy", silent: true);
            Assert.That(roles.MindHasRole<SpyRoleComponent>(mind, out var role), Is.True);
            role!.Value.Comp2.Rule = ruleId;

            pda = em.SpawnAttachedTo("PassengerPDA", map.GridCoords);
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(spy, pda), Is.True);
            var uplink = em.AddComponent<SpyUplinkComponent>(pda);
            uplink.Rule = ruleId;
            uplink.OwnerMind = mind;
            uplink.RingtoneCode = code;

            var kit = em.SpawnAttachedTo(caseId, map.GridCoords);
            var board = em.GetComponent<SpyRuleComponent>(ruleId);
            board.BeginRefresh(server.Timing.CurTime);
            board.CurrentBounties.Add(bountyId, new SpyBounty(bountyId, bountyId, string.Empty,
                new SpriteSpecifier.EntityPrototype(equipmentId), "SpyAmmunition"));
            board.Targets.Add(bountyId, [kit]);

            var change = new SetSelectorChangeSetMessage(0) { Actor = spy, UiKey = SetSelectorUIKey.Key };
            var approve = new SetSelectorApproveMessage { Actor = spy, UiKey = SetSelectorUIKey.Key };
            em.EventBus.RaiseLocalEvent(kit, change);
            em.EventBus.RaiseLocalEvent(kit, approve);
            issued = board.Targets[bountyId].Single();
            Assert.That(em.GetComponent<MetaDataComponent>(issued).EntityPrototype?.ID, Is.EqualTo(equipmentId));
            Assert.That(em.EntityExists(kit), Is.False);
            if (server.System<SharedContainerSystem>().TryGetContainingContainer(issued, out var sheath))
                Assert.That(server.System<SharedContainerSystem>().Remove(issued, sheath), Is.True);
            copy = em.SpawnAttachedTo(equipmentId, map.GridCoords);

            var ui = server.System<SharedUserInterfaceSystem>();
            ui.OpenUi(pda, PdaUiKey.Key, spy);
            var show = new PdaShowSpyUplinkMessage { Actor = spy, UiKey = PdaUiKey.Key };
            em.EventBus.RaiseLocalEvent(pda, show);
            Assert.That(ui.IsUiOpen(pda, SpyUplinkUiKey.Key, spy), Is.False);
            SetRingtone();
            em.EventBus.RaiseLocalEvent(pda, show);
            Assert.That(ui.IsUiOpen(pda, SpyUplinkUiKey.Key, spy), Is.True);
        });

        await pair.RunSeconds(1);
        await server.WaitAssertion(() =>
        {
            SetRingtone();
            Assert.That(server.System<SharedUserInterfaceSystem>().IsUiOpen(pda, SpyUplinkUiKey.Key, spy), Is.False);
            server.System<SharedInteractionSystem>().InteractUsing(spy, pda, issued, map.GridCoords);
            Assert.That(em.HasComponent<ActiveScannerComponent>(pda), Is.False);
        });

        await pair.RunSeconds(1);
        await server.WaitAssertion(() =>
        {
            SetRingtone();
            server.System<SharedInteractionSystem>().InteractUsing(spy, pda, copy, map.GridCoords);
            Assert.That(em.HasComponent<ActiveScannerComponent>(pda), Is.False);
            server.System<SharedInteractionSystem>().InteractUsing(spy, pda, issued, map.GridCoords);
            Assert.That(em.HasComponent<ActiveScannerComponent>(pda), Is.True);
        });

        await pair.RunSeconds(12);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(issued), Is.False);
            Assert.That(em.EntityExists(copy), Is.True);
            Assert.That(em.GetComponent<SpyUplinkComponent>(pda).AvailableRewards, Is.EqualTo(new[] { "SpyAmmunition" }));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task GnomeStartsWithPowersAndPermanentStash()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        await server.WaitAssertion(() =>
        {
            var gnome = em.SpawnAttachedTo("MobGnome", map.GridCoords);
            Assert.That(em.HasComponent<GhostRoleComponent>(gnome), Is.True);
            Assert.That(em.HasComponent<PsionicInvisibilityPowerComponent>(gnome), Is.False);
            Assert.That(em.GetComponent<PsionicRegenerationPowerComponent>(gnome).ActionEntity, Is.Not.Null);
            var thief = em.GetComponent<ThievingComponent>(gnome);
            Assert.That(thief.Stealthy || thief.AllowStealthToggle, Is.False);
            var stash = em.GetComponent<ImplantedComponent>(gnome).ImplantContainer.ContainedEntities
                .Single(uid => em.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == "GnomeStorageImplant");
            var implant = em.GetComponent<SubdermalImplantComponent>(stash);
            Assert.That(implant.Permanent, Is.True);
            Assert.That(implant.Action, Is.Not.Null);
            Assert.That(em.HasComponent<StorageComponent>(stash), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FungalinScrubbingPreservesOxygen()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var scrubber = server.System<GasVentScrubberSystem>();
            var portable = server.EntMan.SpawnAttachedTo("PortableScrubber", map.GridCoords);
            var portableFilters = server.EntMan.GetComponent<PortableScrubberComponent>(portable).FilterGases;
            foreach (var filters in new[] { GasVentScrubberData.FilterModePreset.FilterGases, portableFilters })
            {
                var air = new GasMixture(Atmospherics.CellVolume);
                var waste = new GasMixture(Atmospherics.CellVolume);
                air.SetMoles(Gas.Fungalin, 5);
                air.SetMoles(Gas.Oxygen, 20);

                Assert.That(scrubber.Scrub(1f, air.Volume, ScrubberPumpDirection.Scrubbing, filters, air, waste), Is.True);
                Assert.That(waste.GetMoles(Gas.Fungalin), Is.EqualTo(5f));
                Assert.That(air.GetMoles(Gas.Fungalin), Is.Zero);
                Assert.That(air.GetMoles(Gas.Oxygen), Is.EqualTo(20f));
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FungalinReachesTheLungsAndBothSporeSourcesShareTheLimit()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        await server.WaitAssertion(() =>
        {
            var air = new GasMixture(Atmospherics.CellVolume);
            air.SetMoles(Gas.Fungalin, 50);
            var inhaled = server.System<LungSystem>().GasToReagent(air.RemoveVolume(Atmospherics.BreathVolume));
            Assert.That(inhaled.GetTotalPrototypeQuantity("Fungalin") > 6, Is.True);
            Assert.That(server.ProtoMan.Index<ReagentPrototype>("Fungalin").Metabolisms!.ContainsKey("Gas"), Is.True);

            // Simulate the occupied population slots without starting eighty AIs.
            for (var i = 0; i < 79; i++)
                em.AddComponent<GiantMushroomPopulationComponent>(em.SpawnAttachedTo(null, map.GridCoords));

            em.SpawnAttachedTo("GiantSporeSpawner", map.GridCoords);
            em.SpawnAttachedTo("GiantSporeSpawner", map.GridCoords);
            Assert.That(em.EntityQuery<MetaDataComponent>()
                .Count(m => m.EntityPrototype?.ID == "GiantSpore"), Is.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SporesDecayOutsideStorageAndGrowOneMushroom()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        await server.WaitAssertion(() =>
        {
            var mother = em.SpawnAttachedTo("MomMushroom", map.GridCoords);
            var spawner = em.GetComponent<TimedSpawnerComponent>(mother);
            Assert.That(spawner.IntervalSeconds, Is.EqualTo(40));
            spawner.NextFire = TimeSpan.Zero;
        });
        await pair.RunTicksSync(2);
        EntityUid free = default, stored = default;
        await server.WaitAssertion(() =>
        {
            var spores = em.AllComponentsList<PassiveDamageComponent>()
                .Where(e => em.GetComponent<MetaDataComponent>(e.Uid).EntityPrototype?.ID == "GiantSpore")
                .Select(e => e.Uid).ToList();
            Assert.That(spores.Count, Is.InRange(2, 5));
            free = spores[0];
            stored = spores[1];
            Assert.That(em.HasComponent<CanEscapeInventoryComponent>(stored), Is.True);
            var bag = em.SpawnAttachedTo("ClothingBackpack", map.GridCoords);
            Assert.That(server.System<SharedContainerSystem>().Insert(stored,
                em.GetComponent<StorageComponent>(bag).Container), Is.True);
            em.GetComponent<PassiveDamageComponent>(free).NextDamage = TimeSpan.Zero;
            em.GetComponent<PassiveDamageComponent>(stored).NextDamage = TimeSpan.Zero;
        });
        await pair.RunTicksSync(2);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<DamageableComponent>(free).TotalDamage > 0, Is.True);
            Assert.That(em.GetComponent<DamageableComponent>(stored).TotalDamage == 0, Is.True);
            var damage = new DamageSpecifier(server.ProtoMan.Index<DamageTypePrototype>("Cellular"), 10);
            server.System<DamageableSystem>().TryChangeDamage(free, damage, ignoreResistances: true);
        });
        await pair.RunTicksSync(2);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(free), Is.False);
            Assert.That(em.EntityExists(stored), Is.True);
            var mushrooms = em.EntityQuery<MetaDataComponent>()
                .Count(m => m.EntityPrototype?.ID is "GiantMushroom" or "LesserMushroom");
            Assert.That(mushrooms, Is.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }
}
