// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Body.Systems;
using Content.Shared.Atmos;
using Content.Client._Pirate.Arenas;
using Content.Client._Pirate.GunGame;
using Content.Client._Pirate.Suspicion.UserInterface.Widgets;
using Content.Goobstation.Common.CCVar;
using Content.Server._Pirate.CaptureTheFlag;
using Content.Server.Fluids.EntitySystems;
using Content.Shared._Pirate.Arenas;
using Content.Server._Pirate.GunGame.Components;
using Content.IntegrationTests.Pair;
using Content.Server.GameTicking;
using Content.Server.Ghost;
using Content.Server.Maps;
using Content.Server.Medical;
using Content.Server._EinsteinEngines.Atmos.Components;
using Content.Server.Store.Systems;
using Content.Server.Preferences.Managers;
using Content.Shared.Body.Part;
using Content.Shared.Body.Components;
using Content.Shared.Mobs;
using Content.Shared.Body.Systems;
using Content.Shared.CCVar;
using Content.Shared.Chemistry.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Preferences;
using Content.Shared.Mobs.Systems;
using Content.Shared.Store;
using Content.Shared.Store.Components;
using Content.Shared.Weapons.Hitscan.Events;
using Content.Shared.Weapons.Misc;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Client.UserInterface;
using Label = Robust.Client.UserInterface.Controls.Label;
using Robust.Server.Console;
using Robust.Shared.Containers;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
[Category("PirateArena")]
[Explicit("Run arena integration tests manually.")]
public sealed class PirateArenaIsolationTest
{
    [Test]
    public async Task CrashedReachKeepsBreathableAirAfterAFuelBarrelExplodes()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var em = server.EntMan;
        var other = await Connect(pair, "CrashedReachWitness");
        await server.WaitAssertion(() =>
        {
            var preferences = server.ResolveDependency<IServerPreferencesManager>();
            var human = HumanoidCharacterProfile.DefaultWithSpecies("Human");
            preferences.SetProfile(pair.Player!.UserId, 0, human).Wait();
            preferences.SetProfile(other.UserId, 0, human).Wait();
            server.CfgMan.SetCVar(CCVars.SSSPreparingDuration, 120);
            server.CfgMan.SetCVar(CCVars.GameMap, "CrashedReachSS");
            var ticker = server.System<GameTicker>();
            ticker.SetGamePreset("Suspicion", resetDelay: 1);
            ticker.ToggleReadyAll(true);
            ticker.StartRound();
            Assert.That(ticker.CurrentPreset?.ID, Is.EqualTo("Suspicion"));
        });
        var west = pair.Player!.AttachedEntity!.Value;
        var east = other.AttachedEntity!.Value;
        var transform = server.System<SharedTransformSystem>();
        var atmos = server.System<AtmosphereSystem>();
        EntityUid barrel = default;
        await server.WaitAssertion(() =>
        {
            var grid = em.GetComponent<TransformComponent>(west).GridUid!.Value;
            var query = em.EntityQueryEnumerator<MetaDataComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out var meta, out var xform))
            {
                if (meta.EntityPrototype?.ID == "N14RedBarrelFull" && xform.GridUid == grid &&
                    xform.Coordinates.Position == new Vector2(22.5f, -22.5f))
                    barrel = uid;
            }
            Assert.That(barrel, Is.Not.EqualTo(EntityUid.Invalid));
            transform.SetCoordinates(west, new EntityCoordinates(grid, -9.5f, -4.5f));
            transform.SetCoordinates(east, new EntityCoordinates(grid, 31.5f, 12.5f));
            var shot = new DamageSpecifier(server.ProtoMan.Index<DamageTypePrototype>("Piercing"), 100);
            server.System<DamageableSystem>().ChangeDamage(barrel, shot, ignoreResistances: true);
        });
        await pair.RunTicksSync(server.Timing.TickRate * 45);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(barrel), Is.False);
            var map = em.GetComponent<TransformComponent>(west).MapUid!.Value;
            CheckAir("exterior", em.GetComponent<MapAtmosphereComponent>(map).Mixture);
            foreach (var body in new[] { west, east })
            {
                CheckAir(em.GetComponent<TransformComponent>(body).Coordinates.ToString(), atmos.GetTileMixture(body)!);
                Assert.That(server.System<RespiratorSystem>().IsBreathing(body), Is.True);
                Assert.That(server.System<MobStateSystem>().IsAlive(body), Is.True);
            }
        });
        await pair.CleanReturnAsync();

        static void CheckAir(string location, GasMixture air)
        {
            var oxygen = air.GetMoles(Gas.Oxygen) / air.TotalMoles * air.Pressure;
            TestContext.Out.WriteLine($"{location} — {air.Pressure:F1} kPa, oxygen {oxygen:F1} kPa");
            Assert.That(air.Pressure, Is.InRange(85f, 115f), location);
            Assert.That(oxygen, Is.InRange(16f, 25f), location);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task SuspicionHudUpdatesWhenTheDetectiveDefibrillatorRevivesAPlayer(bool ghosted)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var medic = await Connect(pair, "ArenaDefibMedic");
        var player = pair.Player!;
        await pair.Client.WaitPost(() => pair.Client.CfgMan.SetCVar(GoobCVars.RoundIntroEnabled, false));
        await server.WaitAssertion(() =>
        {
            var preferences = server.ResolveDependency<IServerPreferencesManager>();
            var human = HumanoidCharacterProfile.DefaultWithSpecies("Human");
            preferences.SetProfile(player.UserId, 0, human).Wait();
            preferences.SetProfile(medic.UserId, 0, human).Wait();
            server.CfgMan.SetCVar(CCVars.SSSPreparingDuration, 120);
            server.CfgMan.SetCVar(CCVars.GameMap, "1v1CitySSS");
            var ticker = server.System<GameTicker>();
            ticker.SetGamePreset("Suspicion", resetDelay: 1);
            ticker.ToggleReadyAll(true);
            ticker.StartRound();
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
        });
        await pair.RunUntilSynced();
        var body = player.AttachedEntity!.Value;
        var doctor = medic.AttachedEntity!.Value;
        var states = server.System<MobStateSystem>();
        await server.WaitPost(() => states.ChangeMobState(body, MobState.Dead));
        await pair.RunTicksSync(4);
        await pair.RunUntilSynced();
        await pair.Client.WaitAssertion(() =>
            Assert.That(HealthLabel(), Is.EqualTo(Loc.GetString("suspicion-status-ui-health-dead"))));

        await server.WaitAssertion(() =>
        {
            if (ghosted)
            {
                server.ResolveDependency<IServerConsoleHost>().ExecuteCommand(player, "ghost");
                Assert.That(player.AttachedEntity, Is.Not.EqualTo(body));
            }
            var coords = server.EntMan.GetComponent<TransformComponent>(body).Coordinates;
            server.System<SharedTransformSystem>().SetCoordinates(doctor, coords.Offset(new Vector2(0.5f, 0)));
            var defib = server.EntMan.SpawnEntity("SSSDefibrillator", coords);
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(doctor, defib));
            Assert.That(server.System<ItemToggleSystem>().TryActivate(defib, doctor));
            Assert.That(server.System<DefibrillatorSystem>().TryStartZap(defib, body, doctor));
        });
        await pair.RunTicksSync(server.Timing.TickRate * 21);
        await server.WaitAssertion(() =>
        {
            Assert.That(states.IsDead(body), Is.False);
            if (ghosted)
                Assert.That(server.System<GhostSystem>().TryReturnToBody(player), Is.True);
            Assert.That(player.AttachedEntity, Is.EqualTo(body));
        });
        await pair.RunTicksSync(4);
        await pair.RunUntilSynced();
        await pair.Client.WaitAssertion(() => Assert.That(HealthLabel(), Does.StartWith("♥")));
        await pair.CleanReturnAsync();

        string? HealthLabel()
        {
            var viewport = ArenaScoreboard.FindViewport(pair.Client.ResolveDependency<IUserInterfaceManager>());
            return viewport?.Children.OfType<SSSStatusGui>().SingleOrDefault()?.FindControl<Label>("HealthNumber").Text;
        }
    }

    [Test]
    public async Task SuspicionStockIsPrivateAndSurvivesStoreRefresh()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var stores = server.System<StoreSystem>();
            var standard = em.SpawnEntity("UplinkImplant", map.GridCoords);
            var standardStore = em.GetComponent<StoreComponent>(standard);
            var arena = em.SpawnEntity("SusTraitorUplinkImplant", map.GridCoords);
            var arenaStore = em.GetComponent<StoreComponent>(arena);
            var detective = em.SpawnEntity("SusDetectiveUplinkImplant", map.GridCoords);
            var detectiveStore = em.GetComponent<StoreComponent>(detective);
            var buyer = em.SpawnEntity("MobHuman", map.GridCoords);
            const string listingId = "UplinkPistolViperSSS";
            stores.RefreshAllListings(arenaStore);
            Assert.That(standardStore.FullListingsCatalog.Any(x => x.ID == listingId), Is.False);
            var listing = arenaStore.FullListingsCatalog.Single(l => l.ID == listingId);
            Assert.That(stores.GetAvailableListings(buyer, arena, arenaStore).Any(l => l.ID == listingId));
            Assert.That(stores.GetAvailableListings(buyer, detective, detectiveStore).Any(l => l.ID == listingId), Is.False);
            var before = arenaStore.Balance["Telecrystal"];
            var price = listing.Cost["Telecrystal"];
            em.EventBus.RaiseLocalEvent(arena, new StoreBuyListingMessage(listingId) { Actor = buyer });
            Assert.That(arenaStore.Balance["Telecrystal"], Is.EqualTo(before - price));
            Assert.That(listing.PurchaseAmount, Is.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task GunGameRespawnsAnOfflineDeathAndEndsWithoutRearming()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var em = server.EntMan;
        var ticker = server.System<GameTicker>();
        var other = await Connect(pair, "ArenaDisconnect");
        await server.WaitPost(() => server.ResolveDependency<IServerPreferencesManager>()
            .SetProfile(other.UserId, 0, HumanoidCharacterProfile.DefaultWithSpecies("Experiment")).Wait());
        await server.WaitPost(() =>
        {
            server.CfgMan.SetCVar(CCVars.GameMap, "MW-Dock");
            ticker.SetGamePreset("GunGame", resetDelay: 1);
            ticker.ToggleReadyAll(true);
            ticker.StartRound();
        });
        await pair.RunTicksSync(5);
        var victim = other.AttachedEntity!.Value;
        var shooter = pair.Player!.AttachedEntity!.Value;
        var rule = em.EntityQuery<GunGameRuleComponent>().Single();
        void Kill(EntityUid target)
        {
            var chest = server.System<SharedBodySystem>().GetBodyChildrenOfType(target, BodyPartType.Chest).Single().Id;
            var damage = new DamageSpecifier(server.ProtoMan.Index<DamageTypePrototype>("Blunt"), 400);
            server.System<DamageableSystem>().ChangeDamage(chest, damage, ignoreResistances: true, origin: shooter, canMiss: false);
            Assert.That(server.System<MobStateSystem>().IsDead(target), Is.True);
        }

        await server.RemoveDummySession(other);
        await server.WaitAssertion(() =>
        {
            rule.KillsPerWeapon = 2;
            Kill(victim);
            Assert.That(rule.PlayerInfo[pair.Player.UserId].Kills, Is.EqualTo(1));
        });
        await pair.RunTicksSync(server.Timing.TickRate * 5);
        var returning = await Connect(pair, "ArenaDisconnect");
        await pair.RunTicksSync(12);
        var next = returning.AttachedEntity!.Value;
        await server.WaitAssertion(() =>
        {
            Assert.That(next, Is.Not.EqualTo(victim));
            Assert.That(em.EntityExists(victim), Is.False);
            Assert.That(em.GetComponent<GunGameTrackerComponent>(next).CurrentRewards, Is.Not.Empty);
            ticker.MakeJoinGame(returning, EntityUid.Invalid, silent: true);
            Assert.That(returning.AttachedEntity, Is.EqualTo(next));
            var player = rule.PlayerInfo[pair.Player.UserId];
            while (player.RewardQueue.Count > 1)
                player.RewardQueue.Dequeue();
            Kill(next);
            Assert.That(rule.Victor, Is.EqualTo(pair.Player.UserId));
        });
        await pair.RunTicksSync(server.Timing.TickRate * 5);
        await server.WaitAssertion(() =>
        {
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.PostRound));
            // A gibbed body may transfer its mind to a brain or a ghost after the winning hit.
            Assert.That(em.EntityQuery<GunGameTrackerComponent>().Any(body =>
                body.Player == returning.UserId && (!body.DeathRecorded || body.CurrentRewards.Count != 0)), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("Vox")]
    [TestCase("Plasmaman")]
    public async Task GunGameTradeCreditsBothPlayersWithoutHealingTheDefeatedShooter(string species)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var ticker = server.System<GameTicker>();
        var opponent = await Connect(pair, "ArenaTrade");
        await server.WaitPost(() => server.ResolveDependency<IServerPreferencesManager>()
            .SetProfile(pair.Player!.UserId, 0, HumanoidCharacterProfile.DefaultWithSpecies(species)).Wait());
        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(CCVars.GameMap, "MW-Dock");
            ticker.SetGamePreset("GunGame", resetDelay: 1);
            ticker.ToggleReadyAll(true);
            ticker.StartRound();

            var rule = server.EntMan.EntityQuery<GunGameRuleComponent>().Single();
            var shooter = pair.Player!.AttachedEntity!.Value;
            var other = opponent.AttachedEntity!.Value;
            var internals = server.EntMan.GetComponent<InternalsComponent>(shooter);
            var startTank = internals.GasTankEntity;
            Assert.That(startTank, Is.Not.Null);
            var states = server.System<MobStateSystem>();
            states.ChangeMobState(other, MobState.Dead, origin: shooter);
            Assert.That(internals.GasTankEntity, Is.EqualTo(startTank));
            if (species == "Plasmaman")
                Assert.That(server.EntMan.GetComponent<IgniteFromGasComponent>(shooter).HasImmunity, Is.True);
            states.ChangeMobState(shooter, MobState.Dead, origin: other);
            Assert.That(rule.PlayerInfo[pair.Player.UserId].RewardQueue, Has.Count.EqualTo(30));
            Assert.That(rule.PlayerInfo[opponent.UserId].RewardQueue, Has.Count.EqualTo(30));
            Assert.That(states.IsDead(other), Is.True);
            Assert.That(server.EntMan.GetComponent<GunGameTrackerComponent>(other).CurrentRewards, Is.Empty);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task GunGameGhostCreditsTheLastOpponentOnce()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var ticker = server.System<GameTicker>();
        var first = await Connect(pair, "ArenaFirstHit");
        var last = await Connect(pair, "ArenaLastHit");
        await Connect(pair, "ArenaFourth");
        await pair.Client.WaitPost(() => pair.Client.CfgMan.SetCVar(GoobCVars.RoundIntroEnabled, false));
        await server.WaitPost(() =>
        {
            server.CfgMan.SetCVar(CCVars.GameMap, "MW-Dock");
            ticker.SetGamePreset("GunGame", resetDelay: 1);
            ticker.ToggleReadyAll(true);
            ticker.StartRound();
        });

        var rule = server.EntMan.EntityQuery<GunGameRuleComponent>().Single();
        var session = pair.Player!;
        var body = session.AttachedEntity!.Value;
        await server.WaitAssertion(() =>
        {
            rule.KillsPerWeapon = 2;
            Hit(body, first.AttachedEntity!.Value, 12);
            Hit(body, last.AttachedEntity!.Value, 2);
            Hit(body, body, 3);
            server.ResolveDependency<IServerConsoleHost>().ExecuteCommand(session, "ghost");
            Assert.That(rule.PlayerInfo[first.UserId].Kills, Is.Zero);
            Assert.That(rule.PlayerInfo[last.UserId].Kills, Is.EqualTo(1));
            Assert.That(rule.PlayerInfo[session.UserId].Kills, Is.Zero);
        });
        await pair.RunTicksSync((int) Math.Ceiling(rule.RespawnDelay.TotalSeconds * server.Timing.TickRate) + 2);
        await pair.RunUntilSynced();
        await pair.Client.WaitAssertion(() =>
        {
            var viewport = ArenaScoreboard.FindViewport(pair.Client.ResolveDependency<IUserInterfaceManager>());
            var scoreboard = viewport?.Children.OfType<GunGameScoreboard>().SingleOrDefault();
            Assert.That(scoreboard, Is.Not.Null);
            var rows = scoreboard!.GetChild(0).Children.OfType<Label>().Where(label => label.Visible).ToArray();
            Assert.That(rows, Has.Length.EqualTo(4), "The title and three leaders are visible with four participants.");
            Assert.That(rows[1].Text, Is.EqualTo(Loc.GetString("pirate-gun-game-hud-leader",
                ("place", 1), ("name", last.Name), ("stage", 1), ("total", 31))));
        });
        await server.WaitAssertion(() =>
        {
            Assert.That(server.EntMan.HasComponent<GunGameTrackerComponent>(session.AttachedEntity), Is.True);
            Assert.That(session.AttachedEntity, Is.Not.EqualTo(body));
            var next = session.AttachedEntity!.Value;
            Hit(next, next, 3);
            server.ResolveDependency<IServerConsoleHost>().ExecuteCommand(session, "ghost");
            Assert.That(rule.PlayerInfo.Values.Sum(info => info.Kills), Is.EqualTo(1), "Self damage on a new life gives no kill.");
        });
        await pair.CleanReturnAsync();

        void Hit(EntityUid victim, EntityUid attacker, int amount)
        {
            var chest = server.System<SharedBodySystem>().GetBodyChildrenOfType(victim, BodyPartType.Chest).Single().Id;
            var blunt = server.ProtoMan.Index<DamageTypePrototype>("Blunt");
            server.System<DamageableSystem>().ChangeDamage(chest, new DamageSpecifier(blunt, amount),
                ignoreResistances: true, origin: attacker, canMiss: false);
        }
    }

    [Test]
    public async Task XrayEliminationAwardsThePythonAndRespawnsTheVictim()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var em = server.EntMan;
        var ticker = server.System<GameTicker>();
        var dummy = await Connect(pair, "ArenaXrayTarget");
        var session = pair.Player!;
        await server.WaitPost(() =>
        {
            server.ResolveDependency<IServerPreferencesManager>()
                .SetProfile(dummy.UserId, 0, HumanoidCharacterProfile.DefaultWithSpecies("Experiment")).Wait();
            server.CfgMan.SetCVar(CCVars.GameMap, "MW-Dock");
            ticker.SetGamePreset("GunGame", resetDelay: 1);
            ticker.ToggleReadyAll(true);
            ticker.StartRound();
        });

        var rule = em.EntityQuery<GunGameRuleComponent>().Single();
        var shooter = session.AttachedEntity!.Value;
        var states = server.System<MobStateSystem>();
        EntityUid xray = default;
        await server.WaitAssertion(() =>
        {
            var stages = rule.PlayerInfo[session.UserId].RewardQueue;
            while (stages.Peek().Id != "GunGameNinja")
                stages.Dequeue();
            states.ChangeMobState(dummy.AttachedEntity!.Value, MobState.SoftCritical, origin: shooter);
            Assert.That(stages.Peek().Id, Is.EqualTo("GunGameWarOpsCrew"));
            xray = server.System<SharedHandsSystem>().EnumerateHeld(shooter)
                .Single(item => em.GetComponent<MetaDataComponent>(item).EntityPrototype?.ID == "WeaponXrayCannon");
        });
        await pair.RunTicksSync(2);
        var target = dummy.AttachedEntity!.Value;
        await server.WaitAssertion(() =>
        {
            var damage = server.System<DamageableSystem>();
            var chest = server.System<SharedBodySystem>().GetBodyChildrenOfType(target, BodyPartType.Chest).Single().Id;
            damage.ChangeDamage(chest, new DamageSpecifier(server.ProtoMan.Index<DamageTypePrototype>("Blunt"), 95),
                ignoreResistances: true, canMiss: false);
            Assert.That(states.IsAlive(target), Is.True);

            var beam = em.SpawnEntity("XrayLaser", em.GetComponent<TransformComponent>(target).Coordinates);
            var hit = new HitscanRaycastFiredEvent { Data = new HitscanRaycastFiredData { Gun = xray, Shooter = shooter, HitEntity = target } };
            for (var i = 0; i < 10 && !em.GetComponent<GunGameTrackerComponent>(target).DeathRecorded; i++)
                em.EventBus.RaiseLocalEvent(beam, ref hit);
            Assert.That(rule.PlayerInfo[session.UserId].RewardQueue.Peek().Id, Is.EqualTo("GunGameBotanist"));
            Assert.That(server.System<SharedHandsSystem>().EnumerateHeld(shooter)
                .Select(item => em.GetComponent<MetaDataComponent>(item).EntityPrototype?.ID), Does.Contain("WeaponRevolverPython"));
            Assert.That(states.IsDead(target), Is.False, "The X-ray shooter advances as soon as their target is critical.");
            states.ChangeMobState(target, MobState.Dead, origin: shooter);
            Assert.That(rule.PlayerInfo[session.UserId].RewardQueue.Peek().Id, Is.EqualTo("GunGameBotanist"));
        });
        await pair.RunTicksSync(2);
        await server.WaitAssertion(() =>
        {
            Assert.That(dummy.AttachedEntity, Is.Not.EqualTo(target));
            Assert.That(em.HasComponent<GunGameTrackerComponent>(dummy.AttachedEntity), Is.True);
            Assert.That(em.EntityExists(xray), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task GunGameTradeEquipsTheNewStageOnRespawn()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var ticker = server.System<GameTicker>();
        var opponent = await Connect(pair, "ArenaDeferredShot");
        await server.WaitPost(() =>
        {
            var preferences = server.ResolveDependency<IServerPreferencesManager>();
            preferences.SetProfile(pair.Player!.UserId, 0, HumanoidCharacterProfile.DefaultWithSpecies("Experiment")).Wait();
            preferences.SetProfile(opponent.UserId, 0, HumanoidCharacterProfile.DefaultWithSpecies("Experiment")).Wait();
        });
        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(CCVars.GameMap, "MW-Dock");
            ticker.SetGamePreset("GunGame", resetDelay: 1);
            ticker.ToggleReadyAll(true);
            ticker.StartRound();

            var shooter = pair.Player!.AttachedEntity!.Value;
            var victim = opponent.AttachedEntity!.Value;
            var hands = server.System<SharedHandsSystem>();
            var guns = server.System<SharedGunSystem>();
            foreach (var participant in new[] { shooter, victim })
            {
                var starterWeapons = hands.EnumerateHeld(participant).ToArray();
                Assert.That(starterWeapons, Has.Length.EqualTo(2));
                foreach (var weapon in starterWeapons)
                {
                    Assert.That(server.EntMan.GetComponent<MetaDataComponent>(weapon).EntityPrototype?.ID, Is.EqualTo("WeaponSubMachineGunAtreides"));
                    Assert.That(server.EntMan.HasComponent<ArenaMagazineDisplayComponent>(weapon), Is.True);
                    Assert.That(guns.GetMagazineEntity(weapon), Is.Not.Null);
                    Assert.That(guns.GetAmmoCount(weapon), Is.EqualTo(30));
                }
            }

            var states = server.System<MobStateSystem>();
            DamageChest(shooter, 160, victim);
            Assert.That(states.IsCritical(shooter), Is.True);

            // The shot already left the weapon before the shooter was incapacitated.
            DamageChest(victim, 250, shooter);
            Assert.That(states.IsDead(victim), Is.True);
            Assert.That(states.IsCritical(shooter), Is.True);

            var rule = server.EntMan.EntityQuery<GunGameRuleComponent>().Single();
            Assert.That(rule.PlayerInfo[pair.Player.UserId].RewardQueue.Peek().Id, Is.EqualTo("GunGameDeathSquad"));
            Assert.That(server.EntMan.GetComponent<GunGameTrackerComponent>(shooter).CurrentRewards, Is.Empty);
        });
        await pair.RunTicksSync(2);
        await server.WaitAssertion(() =>
        {
            var next = pair.Player!.AttachedEntity!.Value;
            Assert.That(server.System<MobStateSystem>().IsAlive(next), Is.True);
            var held = server.System<SharedHandsSystem>().EnumerateHeld(next)
                .Select(item => server.EntMan.GetComponent<MetaDataComponent>(item).EntityPrototype?.ID);
            Assert.That(held, Does.Contain("WeaponPulseCarbine"));
        });
        await pair.CleanReturnAsync();

        void DamageChest(EntityUid body, int amount, EntityUid origin)
        {
            var chest = server.System<SharedBodySystem>().GetBodyChildrenOfType(body, BodyPartType.Chest).Single().Id;
            var damage = new DamageSpecifier(server.ProtoMan.Index<DamageTypePrototype>("Blunt"), amount);
            server.System<DamageableSystem>().ChangeDamage(chest, damage, ignoreResistances: true, origin: origin, canMiss: false);
        }
    }

    [Test]
    public async Task GunGameQuartermasterStageDisplaysTheEquippedKnuckles()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var opponent = await Connect(pair, "ArenaQuartermaster");
        await server.WaitPost(() => server.ResolveDependency<IServerPreferencesManager>()
            .SetProfile(pair.Player!.UserId, 0, HumanoidCharacterProfile.DefaultWithSpecies("Human")).Wait());
        await server.WaitAssertion(() =>
        {
            var ticker = server.System<GameTicker>();
            server.CfgMan.SetCVar(CCVars.GameMap, "MW-Dock");
            ticker.SetGamePreset("GunGame", resetDelay: 1);
            ticker.ToggleReadyAll(true);
            ticker.StartRound();
            var player = pair.Player!;
            var shooter = player.AttachedEntity!.Value;
            var rule = server.EntMan.EntityQuery<GunGameRuleComponent>().Single();
            var stages = rule.PlayerInfo[player.UserId].RewardQueue;
            while (stages.Count > 3)
                stages.Dequeue();

            server.System<MobStateSystem>().ChangeMobState(opponent.AttachedEntity!.Value, MobState.Dead, origin: shooter);
            Assert.That(stages.Peek().Id, Is.EqualTo("GunGameQM"));
            Assert.That(server.System<InventorySystem>().TryGetSlotEntity(shooter, "gloves", out var gloves), Is.True);
            var weapon = server.EntMan.GetComponent<MetaDataComponent>(gloves!.Value).EntityPrototype!;
            Assert.That(weapon.ID, Is.EqualTo("ClothingHandsKnuckleDustersQM"));
            var report = new RoundEndTextAppendEvent();
            server.EntMan.EventBus.RaiseEvent(EventSource.Local, report);
            Assert.That(report.Text, Does.Contain(weapon.Name));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("TF2-2Fort")]
    [TestCase("D1-Logic")]
    public async Task GunGameStartsOnTheSelectedMapWhenTwoPlayersReadyUp(string map)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var other = await Connect(pair, "GunGameReadyTest");
        await server.WaitAssertion(() =>
        {
            var ticker = server.System<GameTicker>();
            server.CfgMan.SetCVar(CCVars.GameLobbyFallbackEnabled, true);
            Start(allReady: false);
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.PreRoundLobby));

            Start(allReady: true);
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
            Assert.That(server.ResolveDependency<IGameMapManager>().GetSelectedMap()?.ID, Is.EqualTo(map));
            Assert.That(server.EntMan.HasComponent<GunGameTrackerComponent>(pair.Player!.AttachedEntity), Is.True);
            Assert.That(server.EntMan.HasComponent<GunGameTrackerComponent>(other.AttachedEntity), Is.True);

            void Start(bool allReady)
            {
                server.CfgMan.SetCVar(CCVars.GameMap, map);
                ticker.SetGamePreset("GunGame", resetDelay: 1);
                ticker.ToggleReadyAll(allReady);
                ticker.ToggleReady(pair.Player!, true);
                ticker.StartRound();
            }
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("CaptureTheFlag", "CaptureTheFlagArena")]
    [TestCase("GunGame", "CS-Dust2")]
    public async Task ArenaKeepsOocOpenAndCleansLooseItemsAndPuddles(string preset, string map)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var em = server.EntMan;
        await Connect(pair, "ArenaCleanupOpponent");
        EntityUid loose = default, saved = default, puddle = default;
        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(CCVars.OocEnabled, true);
            server.CfgMan.SetCVar(CCVars.OocEnableDuringRound, false);
            server.CfgMan.SetCVar(CCVars.GameMap, map);
            var ticker = server.System<GameTicker>();
            ticker.SetGamePreset(preset, resetDelay: 1);
            ticker.ToggleReadyAll(true);
            ticker.StartRound();
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
            Assert.That(server.CfgMan.GetCVar(CCVars.OocEnabled), Is.True);
            var player = pair.Player!.AttachedEntity!.Value;
            var coords = em.GetComponent<TransformComponent>(player).Coordinates;
            loose = em.SpawnEntity("Paper", coords);
            saved = em.SpawnEntity("Paper", coords);
            Assert.That(server.System<PuddleSystem>().TrySpillAt(coords, new Solution("Blood", 15), out puddle, sound: false));
        });
        await pair.RunTicksSync(2);
        await server.WaitAssertion(() =>
        {
            var containers = server.System<SharedContainerSystem>();
            var storage = containers.EnsureContainer<Container>(pair.Player!.AttachedEntity!.Value, "arena-test-storage");
            Assert.That(containers.Insert(saved, storage), Is.True);
        });
        await pair.RunTicksSync(server.Timing.TickRate * 36);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(loose), Is.False);
            Assert.That(em.EntityExists(puddle), Is.False);
            Assert.That(em.EntityExists(saved), Is.True);
            if (preset == "CaptureTheFlag")
                Assert.That(em.EntityQuery<CaptureTheFlagFlagComponent>().Count(), Is.EqualTo(2));
            else
            {
                Assert.That(em.EntityQuery<CaptureTheFlagBaseComponent>().Count(), Is.Zero);
                var fixtures = em.EntityQuery<MetaDataComponent, TransformComponent>().ToArray();
                Assert.That(fixtures.Any(ent => ent.Item1.EntityPrototype?.ID == "Chair" &&
                    ent.Item2.LocalPosition == new Vector2(-7.5f, -10.5f)), Is.True);
                Assert.That(fixtures.Any(ent => ent.Item1.EntityPrototype?.ID == "WallPlastitaniumIndestructible" &&
                    ent.Item2.LocalPosition == new Vector2(-1.5f, 9.5f)), Is.True);
            }
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(2, true)]
    [TestCase(4, false)]
    public async Task NinjaHookReelsToTheNearFaceButStopsAtAnInterveningWall(int wallX, bool blocked)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        EntityUid gun = default;
        await server.WaitAssertion(() =>
        {
            var maps = server.System<SharedMapSystem>();
            for (var x = 0; x <= 4; x++)
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);
            var start = new EntityCoordinates(map.Grid.Owner, 0.5f, 0.5f);
            em.SpawnEntity("WallSolid", new EntityCoordinates(map.Grid.Owner, wallX + 0.5f, 0.5f));
            var holder = em.SpawnEntity("MobHuman", start);
            gun = em.SpawnEntity("WeaponNinjaChainSickle", start);
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(holder, gun));
            var hook = em.SpawnEntity("ChainSickle", new EntityCoordinates(map.Grid.Owner, 4.5f, 0.5f));
            var joint = server.System<SharedJointSystem>().CreateDistanceJoint(hook, gun, id: SharedGrapplingGunSystem.GrapplingJoint);
            joint.MinLength = 1f;
            joint.MaxLength = 4.2f;
            em.GetComponent<GrapplingGunComponent>(gun).Reeling = true;
        });
        await pair.RunTicksSync(1);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<GrapplingGunComponent>(gun).Reeling, Is.EqualTo(!blocked));
            var attached = em.TryGetComponent<JointComponent>(gun, out var joints) &&
                joints.GetJoints.ContainsKey(SharedGrapplingGunSystem.GrapplingJoint);
            Assert.That(attached, Is.EqualTo(!blocked));
        });
        await pair.CleanReturnAsync();
    }

    private static async Task<ICommonSession> Connect(TestPair pair, string name)
    {
        var server = pair.Server;
        var session = await server.AddDummySession(name);
        await server.WaitPost(() =>
        {
            if (session.Status == SessionStatus.Connected)
                server.PlayerMan.JoinGame(session);
        });
        await pair.RunTicksSync(5);
        return session;
    }
}
