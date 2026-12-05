// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable

using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._Pirate.CaptureTheFlag;
using Content.Client.Gameplay;
using Content.Client.UserInterface.Systems.Ghost.Widgets;
using Content.Goobstation.Common.CCVar;
using Content.Goobstation.Server.MisandryBox.Mind;
using Content.IntegrationTests.Pair;
using Content.Server.Atmos.EntitySystems;
using Content.Server._EinsteinEngines.Atmos.Components;
using Content.Server.Body.Systems;
using Content.Server.Destructible;
using Content.Server.GameTicking;
using Content.Server.Hands.Systems;
using Content.Server.Preferences.Managers;
using Content.Server._Pirate.CaptureTheFlag;
using Content.Shared._Shitmed.Restrict;
using Content.Shared._Pirate.Ghost;
using Content.Shared.Atmos.Components;
using Content.Shared.Body.Components;
using Content.Shared.CCVar;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage.Components;
using Content.Shared.GameTicking;
using Content.Shared.Ghost;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Preferences;
using Content.Shared.Tag;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Client.State;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Server.Console;
using Robust.Server.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Pirate.CaptureTheFlag;

[TestFixture]
[Category("PirateArena")]
[Explicit("Run arena integration tests manually.")]
public sealed class CaptureTheFlagTest
{
    private static readonly ProtoId<TagPrototype> WallTag = "Wall";

    [Test]
    public async Task HullAndCoverSurviveGunfireAndKeepTheCornersPressurized()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        await StartMatch(pair, 1);
        var server = pair.Server;
        var entities = server.EntMan;
        var grid = GetRule(pair).Grid;
        var mapGrid = entities.GetComponent<MapGridComponent>(grid);
        var maps = server.System<SharedMapSystem>();
        var atmos = server.System<AtmosphereSystem>();
        var guns = server.System<SharedGunSystem>();
        var tags = server.System<TagSystem>();
        Vector2i[] directions = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];
        Vector2i[] corners = [new(-18, -7), new(-18, 7), new(18, -7), new(18, 7)];
        var pressures = new Dictionary<Vector2i, float>();
        var targets = new List<(EntityUid Wall, EntityCoordinates Origin, Vector2 Direction)>();

        float Pressure(Vector2i tile) => atmos.GetTileMixture(grid, null, tile, excite: true)!.Pressure;

        await server.WaitAssertion(() =>
        {
            var floor = maps.GetAllTiles(grid, mapGrid).Select(tile => tile.GridIndices).ToHashSet();
            var rim = floor.Where(tile => directions.Any(dir => !floor.Contains(tile + dir))).ToHashSet();
            Assert.That(rim, Is.Not.Empty);
            foreach (var tile in rim)
                Assert.That(atmos.IsTileAirBlocked(grid, tile), Is.True, $"Open hull at {tile}");

            var coverTypes = new HashSet<string>();
            foreach (var tile in floor)
            {
                foreach (var uid in maps.GetAnchoredEntities(grid, mapGrid, tile))
                {
                    if (!tags.HasTag(uid, WallTag))
                        continue;

                    var id = entities.GetComponent<MetaDataComponent>(uid).EntityPrototype!.ID;
                    Assert.That(entities.HasComponent<DestructibleComponent>(uid), Is.False, $"{id} at {tile}");
                    var corner = corners.Any(pos => tile == pos + new Vector2i(0, Math.Sign(pos.Y)));
                    if (!coverTypes.Add(id) && !corner)
                        continue;

                    var approach = directions.First(dir => floor.Contains(tile - dir) && !atmos.IsTileAirBlocked(grid, tile - dir));
                    var center = (Vector2) tile + new Vector2(0.5f);
                    targets.Add((uid, new EntityCoordinates(grid, center - (Vector2) approach), (Vector2) approach));
                }
            }
            Assert.That(coverTypes, Does.Contain("CaptureTheFlagHull"));
            Assert.That(coverTypes, Does.Contain("CaptureTheFlagCover"));
            foreach (var tile in corners)
            {
                pressures[tile] = Pressure(tile);
                Assert.That(pressures[tile], Is.InRange(90f, 110f), $"Corner {tile}");
            }
        });

        for (var volley = 0; volley < 12; volley++)
        {
            await server.WaitPost(() =>
            {
                foreach (var (_, origin, direction) in targets)
                {
                    var bullet = entities.SpawnEntity(volley % 2 == 0 ? "BulletPistol" : "BulletAntiMateriel", origin);
                    guns.ShootProjectile(bullet, direction, Vector2.Zero, null);
                }
            });
            await pair.RunTicksSync(4);
        }

        await pair.RunTicksSync(server.Timing.TickRate * 90);
        await server.WaitAssertion(() =>
        {
            foreach (var (wall, _, _) in targets)
            {
                Assert.That(entities.EntityExists(wall), Is.True);
                Assert.That(entities.GetComponent<DamageableComponent>(wall).TotalDamage.Float(), Is.Positive, $"Shots missed {wall}");
            }
            foreach (var tile in corners)
            {
                var after = Pressure(tile);
                TestContext.Out.WriteLine($"Corner {tile}: {pressures[tile]:F2} -> {after:F2} kPa after gunfire.");
                Assert.That(after, Is.EqualTo(pressures[tile]).Within(1f), $"Pressure loss at {tile}");
            }

            // Open a control breach to verify that the running atmosphere actually vents to space.
            var breach = corners[0] + new Vector2i(0, -1);
            var hullSegment = maps.GetAnchoredEntities(grid, mapGrid, breach).Single(uid => tags.HasTag(uid, WallTag));
            entities.DeleteEntity(hullSegment);
        });
        await pair.RunTicksSync(server.Timing.TickRate * 30);
        await server.WaitAssertion(() =>
        {
            var vented = Pressure(corners[0]);
            TestContext.Out.WriteLine($"Control breach at {corners[0]}: {vented:F2} kPa.");
            Assert.That(vented, Is.LessThan(pressures[corners[0]] - 5f));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CaptureRequiresHomeFlagAndUnlocksGearForBothTeams()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var entMan = server.EntMan;
        var hands = server.System<HandsSystem>();
        var interaction = server.System<SharedInteractionSystem>();
        await SetPlayerSpecies(pair, "Oni");
        await StartMatch(pair, 1, dummySpecies: "Human");
        // Newly equipped weapons have the usual hand-selection attack cooldown.
        await pair.RunTicksSync(server.Timing.TickRate * 2);
        await pair.Client.WaitAssertion(() =>
        {
            Assert.That(pair.Client.ResolveDependency<IStateManager>().CurrentState, Is.TypeOf<GameplayState>());
            AssertScoreboard(pair, 0, 0, 1);
        });
        var rule = GetRule(pair);
        var redSession = server.PlayerMan.Sessions.Single(s => Team(pair, s) == CaptureTheFlagTeam.Red);
        var red = redSession.AttachedEntity!.Value;
        var blue = server.PlayerMan.Sessions.Single(s => Team(pair, s) == CaptureTheFlagTeam.Blue).AttachedEntity!.Value;
        var oni = pair.Player!.AttachedEntity!.Value;
        var redHome = GetHome(pair, CaptureTheFlagTeam.Red);
        var blueHome = GetHome(pair, CaptureTheFlagTeam.Blue);
        var redSupply = redHome.Comp.Supply;
        var blueSupply = blueHome.Comp.Supply;

        await server.WaitAssertion(() =>
        {
            Assert.That(entMan.HasComponent<MapGridComponent>(rule.Grid), Is.True);
            Assert.That(redHome.Comp.Spawns, Has.Count.EqualTo(5));
            Assert.That(blueHome.Comp.Spawns, Has.Count.EqualTo(5));
            Assert.That(server.System<AtmosphereSystem>().IsMixtureProbablySafe(server.System<AtmosphereSystem>().GetTileMixture(red)), Is.True);
            AssertUniform(pair, red, "ClothingUniformJumpsuitColorRed");
            AssertUniform(pair, blue, "ClothingUniformJumpsuitColorBlue");
            Assert.That(entMan.GetComponent<HumanoidAppearanceComponent>(oni).Species.Id, Is.EqualTo("Oni"));
            AssertArenaGunUse(pair, oni, "CaptureTheFlagPistolMk58", "MagazinePistol", 13);
            var inventory = server.System<InventorySystem>();
            foreach (var player in new[] { red, blue })
            {
                Assert.That(inventory.TryGetSlotEntity(player, "pocket2", out var knife), Is.True);
                Assert.That(entMan.GetComponent<MetaDataComponent>(knife!.Value).EntityPrototype?.ID, Is.EqualTo("CombatKnife"));
                AssertSpareMagazines(pair, player, "MagazinePistol", 3, 12);
            }

            MoveTo(pair, red, redSupply);
            Assert.That(GetKitVerbs(pair, red, redSupply), Is.Empty);

            var redFlag = redHome.Comp.Flag;
            var blueFlag = blueHome.Comp.Flag;
            var standPosition = Coordinates(pair, redFlag);
            GrabFlag(pair, red, blueFlag);
            GrabFlag(pair, blue, redFlag);

            MoveTo(pair, red, redHome);
            Use(pair, red, redHome);
            Assert.That(redHome.Comp.Score, Is.Zero, "A capture requires the allied flag at its stand.");

            var containers = server.System<SharedContainerSystem>();
            var bag = entMan.SpawnAttachedTo("ClothingBackpackSatchel", Coordinates(pair, red));
            var bagStorage = containers.GetContainer(bag, "storagebase");
            Assert.That(containers.Insert(blueFlag, bagStorage), Is.False, "Stowing a carried flag would hide it.");

            Assert.That(hands.TryDrop(blue, redFlag), Is.True);
            server.System<SharedTransformSystem>().SetCoordinates(redFlag, standPosition);
            Use(pair, red, redHome);
            Use(pair, red, redFlag);
            Assert.That(redHome.Comp.Score, Is.Zero, "Dropping the allied flag on its stand does not return it.");
            MoveTo(pair, red, redFlag);
            foreach (var item in hands.EnumerateHeld(red).Where(item => item != blueFlag).ToArray())
                Assert.That(hands.TryDrop(red, item), Is.True);

            Assert.That(hands.TryGetEmptyHand(red, out var empty), Is.True);
            Assert.That(hands.TrySetActiveHand(red, empty), Is.True);
            Assert.That(interaction.InteractHand(red, redFlag), Is.True);
            Assert.That(redHome.Comp.Flag, Is.Not.EqualTo(redFlag));

            SetActiveItem(pair, red, blueFlag);
            MoveTo(pair, red, redHome);
            Use(pair, red, redHome.Comp.Flag);
            Assert.That(redHome.Comp.Score, Is.EqualTo(1));
            Use(pair, red, redHome);
            Assert.That(redHome.Comp.Score, Is.EqualTo(1), "The captured flag can only score once, even before its old entity is deleted.");
            Assert.That(rule.Tier, Is.EqualTo(2));
        });

        await pair.RunUntilSynced();
        await pair.RunTicksSync(1);
        await pair.Client.WaitAssertion(() => AssertScoreboard(pair, 1, 0, 2));
        await server.WaitAssertion(() =>
        {
            MoveTo(pair, blue, redSupply);
            Assert.That(GetKitVerbs(pair, blue, redSupply), Is.Empty, "Only allied players can claim equipment.");

            foreach (var (player, supply) in new[] { (red, redSupply), (blue, blueSupply) })
            {
                MoveTo(pair, player, supply);
                Assert.That(GetKitVerbs(pair, player, supply).Select(kit => kit.Priority), Is.EqualTo(new[] { -2 }));
            }

            Capture(pair, blue, redHome, blueHome);
            Assert.That(blueHome.Comp.Score, Is.EqualTo(1));
            Assert.That(rule.Tier, Is.EqualTo(2));

            Capture(pair, red, blueHome, redHome);
            Assert.That(rule.Tier, Is.EqualTo(3));
        });

        var (oniHome, oniSupply) = oni == red ? (redHome, redSupply) : (blueHome, blueSupply);
        await server.WaitAssertion(() => MoveTo(pair, oni, rule.Relay));
        await AdvanceMatch(pair, 32);
        ExecuteVerbEvent staleAmmo = null!;
        await server.WaitAssertion(() =>
        {
            MoveTo(pair, red, redSupply);
            MoveTo(pair, blue, blueSupply);
            var redKits = GetKitVerbs(pair, red, redSupply);
            var blueKits = GetKitVerbs(pair, blue, blueSupply);
            Assert.That(redKits.Select(kit => kit.Priority), Is.EqualTo(new[] { -2, -3 }));
            Assert.That(blueKits.Select(kit => kit.Priority), Is.EqualTo(new[] { -2, -3 }));

            var verbs = server.System<SharedVerbSystem>();
            Assert.That(oniHome.Comp.ReserveCharges, Is.EqualTo(1));
            var starterAmmo = verbs.GetLocalVerbs(oniSupply, oni, typeof(Verb))
                .Single(verb => verb.Text == ReserveAmmoText(pair, "MagazinePistol"));
            staleAmmo = new ExecuteVerbEvent(entMan.GetNetEntity(oniSupply), starterAmmo);
            verbs.ExecuteVerb(redKits[1], red, redSupply);
            verbs.ExecuteVerb(redKits[0], red, redSupply);
            verbs.ExecuteVerb(blueKits[0], blue, blueSupply);
            Assert.That(CountPrototype(pair, "WeaponSubMachineGunDrozd"), Is.EqualTo(1), "One choice per life, including stale menu actions.");
            AssertSpareMagazines(pair, red, "MagazineRifle", 5, 25);
            AssertSpareMagazines(pair, blue, "MagazinePistolSubMachineGun", 3, 30);
            if (oni == red)
                AssertArenaGunUse(pair, oni, "WeaponRifleLecter", "MagazineRifle", 25);
            else
                AssertArenaGunUse(pair, oni, "WeaponSubMachineGunDrozd", "MagazinePistolSubMachineGun", 30);

            server.PlayerMan.SetAttachedEntity(redSession, null);
            server.System<GameTicker>().MakeJoinGame(redSession, EntityUid.Invalid);
            Assert.That(redSession.AttachedEntity, Is.EqualTo(red));
            Assert.That(GetKitVerbs(pair, red, redSupply), Is.Empty, "Re-entry without disconnect preserves the life and its choice.");

            Assert.That(rule.MatchDuration, Is.EqualTo(TimeSpan.FromMinutes(20)));
            Assert.That(rule.ScoreToWin, Is.EqualTo(10));
        });
        await pair.Client.WaitPost(() => pair.Client.EntMan.EntityNetManager!.SendSystemNetworkMessage(staleAmmo));
        await pair.RunTicksSync(3);
        await server.WaitAssertion(() =>
        {
            Assert.That(oniHome.Comp.ReserveCharges, Is.EqualTo(1), "An outdated ammo request must not spend a charge.");
            MoveTo(pair, red, rule.Relay);
        });

        if (oni != red)
            await AdvanceMatch(pair, 32);
        await server.WaitAssertion(() =>
        {
            Assert.That(redHome.Comp.ReserveCharges, Is.EqualTo(1));
            MoveTo(pair, red, redSupply);
            var verbs = server.System<SharedVerbSystem>();
            var ammo = verbs.GetLocalVerbs(redSupply, red, typeof(Verb))
                .Single(verb => verb.Text == ReserveAmmoText(pair, "MagazineRifle"));
            verbs.ExecuteVerb(ammo, red, redSupply);
            Assert.That(redHome.Comp.ReserveCharges, Is.Zero);
            AssertSpareMagazines(pair, red, "MagazineRifle", 7, 25);
        });

        for (var total = 4; total <= 18; total++)
        {
            await server.WaitAssertion(() =>
            {
                if (total % 2 == 0)
                    Capture(pair, blue, redHome, blueHome);
                else
                    Capture(pair, red, blueHome, redHome);
                Assert.That(redHome.Comp.Score + blueHome.Comp.Score, Is.EqualTo(total));
                Assert.That(rule.Tier, Is.EqualTo(1 + (total + 1) / 2));
                Assert.That(rule.Finished, Is.False);
            });
            await server.WaitRunTicks(1);
        }

        var late = await AddSession(pair, "ctf_final_kit");
        await server.WaitAssertion(() =>
        {
            server.System<GameTicker>().MakeJoinGame(late, EntityUid.Invalid);
            var body = late.AttachedEntity!.Value;
            var supply = GetHome(pair, Team(pair, late)).Comp.Supply;
            MoveTo(pair, body, supply);
            var kits = GetKitVerbs(pair, body, supply);
            Assert.That(kits.Select(kit => kit.Priority), Is.EqualTo(Enumerable.Range(2, 9).Select(tier => -tier)));
            var rifle = server.ResolveDependency<IPrototypeManager>().Index(new EntProtoId("CaptureTheFlagPulseRifle"));
            Assert.That(kits[^1].Text, Is.EqualTo(Loc.GetString("ctf-equipment-option", ("tier", 10), ("weapon", rifle.Name))));
            server.System<SharedVerbSystem>().ExecuteVerb(kits[^1], body, supply);
            Assert.That(CountPrototype(pair, "CaptureTheFlagPulseRifle"), Is.EqualTo(1));
        });

        await server.WaitAssertion(() =>
        {
            Capture(pair, red, blueHome, redHome);
            Assert.That(redHome.Comp.Score, Is.EqualTo(10));
            Assert.That(rule.Finished, Is.True);
            Assert.That(server.System<GameTicker>().RunLevel, Is.EqualTo(GameRunLevel.PostRound));
        });

        await server.WaitRunTicks(2);
        await server.WaitAssertion(() =>
        {
            Assert.That(entMan.EntityQuery<CaptureTheFlagFlagComponent>().Count(), Is.EqualTo(2));
            Assert.That(GetRule(pair).Players, Is.Empty);
            Assert.That(GetRule(pair).EndAt, Is.Null);

            var ticker = server.System<GameTicker>();
            ticker.SetGamePreset("sandbox");
            ticker.RestartRound();
            server.CfgMan.SetCVar(CCVars.GameMap, PoolManager.TestMap);
            ticker.ToggleReadyAll(true);
            ticker.StartRound(force: true);

            Assert.That(ticker.CurrentPreset?.ID, Is.EqualTo("Sandbox"));
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
            Assert.That(entMan.EntityQuery<CaptureTheFlagRuleComponent>(), Is.Empty);
            Assert.That(entMan.EntityQuery<CaptureTheFlagFlagComponent>(), Is.Empty);
            Assert.That(entMan.EntityQuery<CaptureTheFlagBodyComponent>(), Is.Empty);
        });
        await pair.RunUntilSynced();
        await pair.RunTicksSync(1);
        await pair.Client.WaitAssertion(() => Assert.That(GetScoreboard(pair), Is.Null));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HristovReloadsWithArenaAmmoOnly()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.EntMan;
        var slots = server.System<ItemSlotsSystem>();
        var guns = server.System<SharedGunSystem>();

        await server.WaitAssertion(() =>
        {
            var rifle = entities.SpawnEntity("CaptureTheFlagHristov", map.GridCoords);
            var spare = entities.SpawnEntity("CaptureTheFlagAntiMaterielMagazine", map.GridCoords);
            var standardMagazine = entities.SpawnEntity("MagazineAntiMateriel", map.GridCoords);
            var arenaRound = entities.SpawnEntity("CaptureTheFlagAntiMaterielCartridge", map.GridCoords);
            var standardRound = entities.SpawnEntity("CartridgeAntiMateriel", map.GridCoords);

            Assert.That(slots.TryEject(rifle, "gun_magazine", null, out var factoryMagazine, doAfter: false), Is.True);
            Assert.That(entities.GetComponent<MetaDataComponent>(factoryMagazine!.Value).EntityPrototype?.ID,
                Is.EqualTo("CaptureTheFlagAntiMaterielMagazine"));
            Assert.That(slots.TryInsert(rifle, "gun_magazine", standardMagazine, null), Is.False);
            Assert.That(slots.TryInsert(rifle, "gun_magazine", spare, null), Is.True);

            Assert.That(slots.TryEject(rifle, "gun_chamber", null, out var factoryRound, doAfter: false), Is.True);
            Assert.That(entities.GetComponent<MetaDataComponent>(factoryRound!.Value).EntityPrototype?.ID,
                Is.EqualTo("CaptureTheFlagAntiMaterielCartridge"));
            Assert.That(guns.GetAmmoCount(spare), Is.EqualTo(5));
            var chamber = entities.GetComponent<ChamberMagazineAmmoProviderComponent>(rifle);
            guns.SetBoltClosed(rifle, chamber, true);
            var fedRound = guns.GetChamberEntity(rifle);
            Assert.That(fedRound, Is.Not.Null);
            Assert.That(entities.GetComponent<MetaDataComponent>(fedRound!.Value).EntityPrototype?.ID,
                Is.EqualTo("CaptureTheFlagAntiMaterielCartridge"));
            guns.SetBoltClosed(rifle, chamber, false);
            Assert.That(slots.TryInsert(rifle, "gun_chamber", standardRound, null), Is.False);
            Assert.That(slots.TryInsert(rifle, "gun_chamber", arenaRound, null), Is.True);

            var magazine = (spare, entities.GetComponent<BallisticAmmoProviderComponent>(spare));
            guns.SetBallisticUnspawned(magazine, 0);
            Assert.That(guns.TryBallisticInsert(magazine, standardRound, null), Is.False);
            var looseRound = entities.SpawnEntity("CaptureTheFlagAntiMaterielCartridge", map.GridCoords);
            Assert.That(guns.TryBallisticInsert(magazine, looseRound, null), Is.True);
            Assert.That(guns.GetAmmoCount(rifle), Is.EqualTo(2));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RemovingRedStandEndsTheMatchAndClosesTheScoreboard()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        await StartMatch(pair, 1);
        await pair.RunUntilSynced();
        await pair.Client.WaitAssertion(() => AssertScoreboard(pair, 0, 0, 1));

        var server = pair.Server;
        var rule = GetRule(pair);
        await server.WaitPost(() => server.EntMan.DeleteEntity(GetHome(pair, CaptureTheFlagTeam.Red)));
        await AdvanceMatch(pair, 1);
        await server.WaitAssertion(() =>
        {
            Assert.That(server.System<GameTicker>().RunLevel, Is.EqualTo(GameRunLevel.PostRound));
            Assert.That(rule.EndAt, Is.Null);
            Assert.That(rule.Players, Is.Empty);
        });
        await pair.RunUntilSynced();
        await pair.Client.WaitAssertion(() => Assert.That(GetScoreboard(pair), Is.Null));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task Dust2HasWorkingOpposingBasesAndSupplyRelay()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        await SetPlayerSpecies(pair, "Human");
        await StartMatch(pair, 1, map: "CS-Dust2");
        var rule = GetRule(pair);
        var session = pair.Player!;
        var team = Team(pair, session);
        var fighter = session.AttachedEntity!.Value;
        var home = GetHome(pair, team);
        var enemy = GetHome(pair, OtherTeam(team));
        await server.WaitAssertion(() =>
        {
            Assert.That(Coordinates(pair, GetHome(pair, CaptureTheFlagTeam.Red)).Position, Is.EqualTo(new Vector2(-7.5f, -10.5f)));
            Assert.That(Coordinates(pair, GetHome(pair, CaptureTheFlagTeam.Blue)).Position, Is.EqualTo(new Vector2(18.5f, 29.5f)));
            Assert.That(Coordinates(pair, rule.Relay).Position, Is.EqualTo(new Vector2(-1.5f, 9.5f)));
            foreach (var baseEntity in new[] { home, enemy })
            {
                Assert.That(baseEntity.Comp.Spawns, Has.Count.EqualTo(4));
                Assert.That(baseEntity.Comp.Supply, Is.Not.EqualTo(EntityUid.Invalid));
            }

            var obstacles = server.EntMan.EntityQuery<MetaDataComponent, TransformComponent>()
                .Where(ent => ent.Item2.ParentUid == rule.Grid).ToArray();
            var chairs = obstacles.Where(ent => ent.Item1.EntityPrototype?.ID == "Chair")
                .Select(ent => ent.Item2.LocalPosition);
            var walls = obstacles.Where(ent => ent.Item1.EntityPrototype?.ID == "WallPlastitaniumIndestructible")
                .Select(ent => ent.Item2.LocalPosition);
            Assert.That(chairs.Any(pos => pos.X is >= -8.5f and <= -6.5f && pos.Y is -10.5f or -11.5f), Is.False);
            Assert.That(walls.Any(pos => pos.X == -1.5f && pos.Y is >= 8.5f and <= 10.5f), Is.False);

            Capture(pair, fighter, enemy, home);
            Assert.That(home.Comp.Score, Is.EqualTo(1));
            MoveTo(pair, fighter, rule.Relay, -0.5f);
        });
        await AdvanceMatch(pair, 35);
        await server.WaitAssertion(() =>
        {
            var relay = server.EntMan.GetComponent<CaptureTheFlagRelayComponent>(rule.Relay);
            Assert.That(relay.Team, Is.EqualTo(team));
            Assert.That(home.Comp.ReserveCharges, Is.EqualTo(1));
            Assert.That(enemy.Comp.ReserveCharges, Is.Zero);
            Assert.That(server.System<RespiratorSystem>().IsBreathing(fighter), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RelayCaptureProducesAContestedSharedReserveWithoutScoring()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var ticker = server.System<GameTicker>();
        await StartMatch(pair, 3, dummySpecies: "Plasmaman");

        var rule = GetRule(pair);
        var relayUid = rule.Relay;
        var relay = server.EntMan.GetComponent<CaptureTheFlagRelayComponent>(relayUid);
        var session = pair.Player!;
        var team = Team(pair, session);
        var player = session.AttachedEntity!.Value;
        var teammate = server.PlayerMan.Sessions.Single(other => other != session && Team(pair, other) == team).AttachedEntity!.Value;
        var opponents = server.PlayerMan.Sessions.Where(other => Team(pair, other) != team).ToArray();
        var opponent = opponents[0].AttachedEntity!.Value;
        var home = GetHome(pair, team);
        var enemyHome = GetHome(pair, OtherTeam(team));
        var verbs = server.System<SharedVerbSystem>();

        await server.WaitAssertion(() =>
        {
            Assert.That(relay.Team, Is.Null);
            MoveTo(pair, player, relayUid, -0.75f);
        });
        await AdvanceMatch(pair, 2);
        await server.WaitAssertion(() =>
        {
            Assert.That(relay.ClaimingTeam, Is.EqualTo(team));
            MoveTo(pair, opponent, relayUid, 0.75f);
        });
        await AdvanceMatch(pair, 2);
        await pair.RunUntilSynced();
        await pair.Client.WaitAssertion(() =>
        {
            var center = GetScoreboard(pair)!.GetChild(0).Children.OfType<Label>().Single(label => label.Visible);
            Assert.That(center.Text, Is.EqualTo(Loc.GetString("ctf-hud-center",
                ("state", Loc.GetString("ctf-center-contested")), ("red", 0), ("blue", 0))));
        });
        await server.WaitAssertion(() =>
        {
            Assert.That(relay.ClaimingTeam, Is.Null, "An opponent interrupts and clears capture progress.");
            MoveTo(pair, opponent, enemyHome);
        });
        await AdvanceMatch(pair, 3);
        await server.WaitAssertion(() => Assert.That(relay.Team, Is.Null, "The complete capture time must elapse again."));
        await AdvanceMatch(pair, 3);
        await server.WaitAssertion(() =>
        {
            Assert.That(relay.Team, Is.EqualTo(team));
            Assert.That(server.EntMan.GetComponent<PointLightComponent>(relayUid).Color,
                Is.EqualTo(Color.FromHex(team == CaptureTheFlagTeam.Red ? "#FF5266" : "#62BAFF")));

            GrabFlag(pair, player, enemyHome.Comp.Flag);
            MoveTo(pair, player, relayUid, -0.75f);
            Use(pair, player, relayUid);
            Assert.That(home.Comp.Score, Is.Zero);
            Assert.That(enemyHome.Comp.Score, Is.Zero);
            Assert.That(rule.Tier, Is.EqualTo(1), "Only scoring flags unlock equipment tiers.");
        });

        await AdvanceMatch(pair, 15);
        await server.WaitAssertion(() =>
        {
            Assert.That(home.Comp.ReserveCharges, Is.Zero);
            foreach (var absent in opponents)
                server.PlayerMan.SetAttachedEntity(absent, null);
        });
        await AdvanceMatch(pair, 15);
        await server.WaitAssertion(() =>
        {
            Assert.That(home.Comp.ReserveCharges, Is.Zero, "An empty opposing team pauses the relay.");
            foreach (var absent in opponents)
                ticker.MakeJoinGame(absent, EntityUid.Invalid);

            MoveTo(pair, opponent, relayUid, 0.75f);
        });
        await AdvanceMatch(pair, 15);
        await server.WaitAssertion(() =>
        {
            Assert.That(home.Comp.ReserveCharges, Is.Zero, "Contested control pauses production too.");
            MoveTo(pair, opponent, enemyHome);
        });
        await AdvanceMatch(pair, 15);
        await server.WaitAssertion(() => Assert.That(home.Comp.ReserveCharges, Is.EqualTo(1), "Production resumes from saved progress."));
        await AdvanceMatch(pair, 55);

        await server.WaitAssertion(() =>
        {
            Assert.That(home.Comp.ReserveCharges, Is.EqualTo(2));
            Assert.That(enemyHome.Comp.ReserveCharges, Is.Zero);
            var magazines = CountPrototype(pair, "MagazinePistol");
            var kits = CountPrototype(pair, "MedkitFilled");
            var ammoText = ReserveAmmoText(pair, "MagazinePistol");
            var medicalText = Loc.GetString("ctf-reserve-medical");
            var smokeText = Loc.GetString("ctf-reserve-smoke");

            MoveTo(pair, opponent, home.Comp.Supply);
            Assert.That(verbs.GetLocalVerbs(home.Comp.Supply, opponent, typeof(Verb)).Select(verb => verb.Text),
                Does.Not.Contain(ammoText).And.Not.Contain(medicalText).And.Not.Contain(smokeText));

            MoveTo(pair, player, home.Comp.Supply);
            MoveTo(pair, teammate, home.Comp.Supply);
            Use(pair, player, home.Comp.Supply);
            Assert.That(home.Comp.ReserveCharges, Is.EqualTo(2), "The normal supply interaction does not spend a charge.");

            var ammo = verbs.GetLocalVerbs(home.Comp.Supply, player, typeof(Verb)).Single(verb => verb.Text == ammoText);
            var medical = verbs.GetLocalVerbs(home.Comp.Supply, teammate, typeof(Verb)).Single(verb => verb.Text == medicalText);
            verbs.ExecuteVerb(ammo, player, home.Comp.Supply);
            Assert.That(home.Comp.ReserveCharges, Is.EqualTo(1));
            verbs.ExecuteVerb(medical, teammate, home.Comp.Supply);
            verbs.ExecuteVerb(ammo, player, home.Comp.Supply);
            Assert.That(home.Comp.ReserveCharges, Is.Zero);
            Assert.That(CountPrototype(pair, "MagazinePistol"), Is.EqualTo(magazines + 2));
            Assert.That(CountPrototype(pair, "MedkitFilled"), Is.EqualTo(kits + 1));
        });

        await AdvanceMatch(pair, 28);
        await server.WaitAssertion(() =>
        {
            Assert.That(home.Comp.ReserveCharges, Is.EqualTo(1));
            var grenades = CountPrototype(pair, "SmokeGrenade");
            var smoke = verbs.GetLocalVerbs(home.Comp.Supply, player, typeof(Verb))
                .Single(verb => verb.Text == Loc.GetString("ctf-reserve-smoke"));
            verbs.ExecuteVerb(smoke, player, home.Comp.Supply);
            Assert.That(home.Comp.ReserveCharges, Is.Zero);
            Assert.That(CountPrototype(pair, "SmokeGrenade"), Is.EqualTo(grenades + 1));

            ticker.RestartRound();
            ticker.SetGamePreset("CaptureTheFlag", resetDelay: 1);
            ticker.ToggleReadyAll(true);
            ticker.StartRound();

            var newRelay = GetRule(pair).Relay;
            Assert.That(newRelay, Is.Not.EqualTo(relayUid));
            Assert.That(server.EntMan.GetComponent<CaptureTheFlagRelayComponent>(newRelay).Team, Is.Null);
            Assert.That(GetHome(pair, team).Comp.ReserveCharges, Is.Zero);
            Assert.That(GetHome(pair, OtherTeam(team)).Comp.ReserveCharges, Is.Zero);
        });
        await pair.RunUntilSynced();
        await pair.CleanReturnAsync();
    }

    [TestCase("Vox", "NitrogenTankFilled")]
    [TestCase("Plasmaman", "PlasmaTankFilledInternals")]
    public async Task ParticipantsCanBreatheWithoutGivingUpTeamGear(string species, string tankPrototype)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        await SetPlayerSpecies(pair, species);
        await StartMatch(pair, 1);

        var player = pair.Player!;
        var body = player.AttachedEntity!.Value;
        var team = Team(pair, player);
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var inventory = server.System<InventorySystem>();
            var respirator = server.System<RespiratorSystem>();
            var ambientAir = server.System<AtmosphereSystem>().GetTileMixture(body);
            Assert.That(entities.GetComponent<HumanoidAppearanceComponent>(body).Species.Id, Is.EqualTo(species));
            Assert.That(ambientAir, Is.Not.Null);
            Assert.That(respirator.CanMetabolizeInhaledAir(body, ambientAir!), Is.False);

            Assert.That(inventory.TryGetSlotEntity(body, "mask", out var mask), Is.True);
            Assert.That(entities.GetComponent<MetaDataComponent>(mask!.Value).EntityPrototype?.ID, Is.EqualTo("ClothingMaskBreath"));
            Assert.That(inventory.TryGetSlotEntity(body, "suitstorage", out var tank), Is.True);
            Assert.That(entities.GetComponent<MetaDataComponent>(tank!.Value).EntityPrototype?.ID, Is.EqualTo(tankPrototype));
            var gas = entities.GetComponent<GasTankComponent>(tank.Value);
            Assert.That(respirator.CanMetabolizeInhaledAir(body, gas.Air), Is.True);
            Assert.That(entities.GetComponent<InternalsComponent>(body).GasTankEntity, Is.EqualTo(tank));
            Assert.That(server.System<InternalsSystem>().AreInternalsWorking(body), Is.True);

            AssertUniform(pair, body, team == CaptureTheFlagTeam.Red ? "ClothingUniformJumpsuitColorRed" : "ClothingUniformJumpsuitColorBlue");
            var hands = server.System<HandsSystem>();
            var startingWeapon = hands.EnumerateHeld(body).Single();
            Assert.That(entities.GetComponent<MetaDataComponent>(startingWeapon).EntityPrototype?.ID,
                Is.EqualTo("CaptureTheFlagPistolMk58"));
            Assert.That(hands.TryGetEmptyHand(body, out _), Is.True);
        });

        await pair.RunTicksSync(Ticks(pair, TimeSpan.FromSeconds(65)));
        await server.WaitAssertion(() =>
        {
            Assert.That(player.AttachedEntity, Is.EqualTo(body));
            Assert.That(server.System<RespiratorSystem>().IsBreathing(body), Is.True);
            Assert.That(server.System<MobStateSystem>().IsAlive(body), Is.True);
            if (species != "Plasmaman")
                return;

            var entities = server.EntMan;
            var sensitivity = entities.GetComponent<IgniteFromGasComponent>(body);
            Assert.That(sensitivity.HasImmunity, Is.True);
            Assert.That(entities.GetComponent<FlammableComponent>(body).OnFire, Is.False);
            var inventory = server.System<InventorySystem>();
            Assert.That(inventory.TryGetSlotEntity(body, "jumpsuit", out var issued), Is.True);
            var uniform = entities.GetComponent<MetaDataComponent>(issued!.Value).EntityPrototype!.ID;
            var ordinary = entities.SpawnAtPosition(uniform, Coordinates(pair, body));
            Assert.That(entities.HasComponent<IgniteFromGasImmunityComponent>(ordinary), Is.False);
            Assert.That(inventory.TryUnequip(body, "jumpsuit", silent: true, force: true), Is.True);
            Assert.That(sensitivity.HasImmunity, Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DeathDropsFlagAndRespawnsAtTeamBase()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var entMan = server.EntMan;
        var opponent = await AddSession(pair, "ctf_synth_opponent");
        await server.WaitPost(() => server.ResolveDependency<IServerPreferencesManager>()
            .SetProfile(opponent.UserId, 0, HumanoidCharacterProfile.DefaultWithSpecies("Synth")).Wait());
        await StartMatch(pair, 0);

        var player = pair.Player!;
        var firstBody = player.AttachedEntity!.Value;
        var team = Team(pair, player);
        var enemyHome = GetHome(pair, OtherTeam(team));
        var enemyFlag = enemyHome.Comp.Flag;
        await server.WaitAssertion(() =>
        {
            GrabFlag(pair, firstBody, enemyFlag);
            server.System<MobStateSystem>().ChangeMobState(firstBody, MobState.Dead);
            Assert.That(entMan.GetComponent<CaptureTheFlagFlagComponent>(enemyFlag).Carrier, Is.Null);
        });

        var rule = GetRule(pair);
        await pair.RunTicksSync(3);
        await pair.Client.WaitAssertion(() => AssertRespawnLabel(pair, 10));
        await pair.RunTicksSync(server.Timing.TickRate);
        await pair.Client.WaitAssertion(() => AssertRespawnLabel(pair, 9));
        await server.WaitAssertion(() => Assert.That(entMan.HasComponent<GhostComponent>(player.AttachedEntity), Is.True));
        await pair.RunTicksSync(Ticks(pair, rule.RespawnDelay - TimeSpan.FromSeconds(1)));
        await server.WaitAssertion(() =>
        {
            var newBody = player.AttachedEntity!.Value;
            Assert.That(newBody, Is.Not.EqualTo(firstBody));
            Assert.That(entMan.EntityExists(firstBody), Is.False);
            Assert.That(Team(pair, player), Is.EqualTo(team));
            Assert.That(GetHome(pair, team).Comp.Spawns.Select(id => Coordinates(pair, id)), Does.Contain(Coordinates(pair, newBody)));
        });
        await pair.RunTicksSync(3);
        await pair.Client.WaitAssertion(() => AssertRespawnLabel(pair, null));

        await pair.RunTicksSync(Ticks(pair, rule.DroppedFlagDuration - rule.RespawnDelay));
        await server.WaitAssertion(() =>
        {
            Assert.That(enemyHome.Comp.Flag, Is.Not.EqualTo(enemyFlag));
            Assert.That(entMan.GetComponent<CaptureTheFlagFlagComponent>(enemyHome.Comp.Flag).AtHome, Is.True);
            var coordinates = Coordinates(pair, enemyHome);
            var lostFlag = enemyHome.Comp.Flag;
            server.System<SharedTransformSystem>().SetCoordinates(lostFlag,
                new EntityCoordinates(coordinates.EntityId, new Vector2(30f, 30f)));
        });

        await pair.RunTicksSync(Ticks(pair, TimeSpan.Zero));
        await server.WaitAssertion(() =>
            Assert.That(entMan.GetComponent<CaptureTheFlagFlagComponent>(enemyHome.Comp.Flag).AtHome, Is.True));
        await pair.CleanReturnAsync();
    }

    [TestCase(MobState.SoftCritical)]
    [TestCase(MobState.Critical)]
    [TestCase(MobState.Alive)]
    public async Task CriticalInjuryOrVoluntaryGhostRequiresAFullRespawnCountdown(MobState state)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        await SetPlayerSpecies(pair, "Experiment");
        await StartMatch(pair, 1);
        var server = pair.Server;
        var session = pair.Player!;
        var body = session.AttachedEntity!.Value;
        var team = Team(pair, session);
        var rule = GetRule(pair);

        await server.WaitAssertion(() =>
        {
            // Without the CTF guard the normal lobby request would be allowed immediately.
            server.CfgMan.SetCVar(CCVars.GhostRespawnDelay, 0);
            if (state == MobState.Alive)
                server.ResolveDependency<IServerConsoleHost>().ExecuteCommand(session, "ghost");
            else
                server.System<MobStateSystem>().ChangeMobState(body, state);
        });

        await pair.RunTicksSync(Ticks(pair, TimeSpan.Zero));
        await server.WaitAssertion(() =>
        {
            Assert.That(server.System<MobStateSystem>().IsDead(body), Is.True);
            Assert.That(server.EntMan.TryGetComponent<GhostComponent>(session.AttachedEntity, out var ghost), Is.True);
            Assert.That(ghost!.CanReturnToBody, Is.False);
        });
        await pair.RunTicksSync(server.Timing.TickRate);
        await pair.Client.WaitAssertion(() =>
        {
            AssertRespawnLabel(pair, 9);
            Assert.That(GetLobbyRespawnButton(pair).Visible, Is.False);
            pair.Client.EntMan.EntityNetManager!.SendSystemNetworkMessage(new GhostRespawnLobbyRequest());
        });
        await pair.RunTicksSync(3);
        await server.WaitAssertion(() => Assert.That(server.EntMan.HasComponent<GhostComponent>(session.AttachedEntity), Is.True));
        await pair.RunTicksSync(Ticks(pair, rule.RespawnDelay - TimeSpan.FromSeconds(1)));
        await server.WaitAssertion(() =>
        {
            var next = session.AttachedEntity!.Value;
            Assert.That(next, Is.Not.EqualTo(body));
            Assert.That(server.EntMan.HasComponent<CaptureTheFlagBodyComponent>(next), Is.True);
            Assert.That(Team(pair, session), Is.EqualTo(team));
            Assert.That(GetHome(pair, team).Comp.Spawns.Select(id => Coordinates(pair, id)), Does.Contain(Coordinates(pair, next)));
            Assert.That(server.EntMan.EntityExists(body), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DisconnectRemovesFightersAndRejoinFillsSmallerTeam()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var ticker = server.System<GameTicker>();
        var initialDummies = await StartMatch(pair, 3);

        var carrier = pair.Player!;
        var startingTeam = Team(pair, carrier);
        var carrierBody = carrier.AttachedEntity!.Value;
        var remainingTeammate = initialDummies.Single(s => Team(pair, s) == startingTeam);
        var opponents = initialDummies.Where(s => Team(pair, s) != startingTeam).ToArray();
        Assert.That(opponents, Has.Length.EqualTo(2));
        var opponentBodies = opponents.Select(s => s.AttachedEntity!.Value).ToArray();
        var rule = GetRule(pair);

        var spectator = await AddSession(pair, "ctf_spectator");
        var opponentFlag = GetHome(pair, OtherTeam(startingTeam)).Comp.Flag;
        var teammateBody = remainingTeammate.AttachedEntity!.Value;
        await server.WaitAssertion(() =>
        {
            ticker.JoinAsObserver(spectator);
            Assert.That(server.EntMan.HasComponent<CaptureTheFlagBodyComponent>(spectator.AttachedEntity), Is.False);
            GrabFlag(pair, carrierBody, opponentFlag);
            GrabFlag(pair, opponentBodies[0], GetHome(pair, startingTeam).Comp.Flag);
        });

        foreach (var opponent in opponents)
            await server.RemoveDummySession(opponent);
        await server.WaitRunTicks(1);

        var home = GetHome(pair, startingTeam);
        await server.WaitAssertion(() =>
        {
            Assert.That(rule.Players.Keys, Is.EquivalentTo(new[] { carrier.UserId, remainingTeammate.UserId }));
            Assert.That(opponentBodies.Any(server.EntMan.EntityExists), Is.False);
            Assert.That(server.EntMan.GetComponent<CaptureTheFlagFlagComponent>(home.Comp.Flag).Carrier, Is.Null);
            MoveTo(pair, carrierBody, home);
            Use(pair, carrierBody, home);
            Assert.That(home.Comp.Score, Is.Zero, "An empty team cannot concede a point.");
            server.System<MobStateSystem>().ChangeMobState(teammateBody, MobState.Dead);
        });

        await pair.RunTicksSync(Ticks(pair, GetRule(pair).RespawnDelay));
        await server.WaitAssertion(() =>
        {
            Assert.That(remainingTeammate.AttachedEntity, Is.Not.EqualTo(teammateBody));
            Assert.That(Team(pair, remainingTeammate), Is.EqualTo(OtherTeam(startingTeam)));
            Assert.That(Team(pair, carrier), Is.EqualTo(startingTeam));
            Assert.That(server.System<HandsSystem>().IsHolding(carrierBody, opponentFlag), Is.True);
        });

        var rebalancedBody = remainingTeammate.AttachedEntity!.Value;
        await server.WaitAssertion(() =>
        {
            server.System<MobStateSystem>().ChangeMobState(rebalancedBody, MobState.Dead);
            Assert.That(server.EntMan.HasComponent<GhostComponent>(remainingTeammate.AttachedEntity), Is.True);
            var temporaryBody = server.EntMan.SpawnEntity(null, Coordinates(pair, rebalancedBody));
            server.EntMan.EnsureComponent<MindContainerComponent>(temporaryBody);
            Assert.That(server.System<TemporaryMindSystem>().TrySwapTempMind(remainingTeammate, temporaryBody), Is.True);
        });
        await server.RemoveDummySession(remainingTeammate);
        var firstLate = await AddSession(pair, "ctf_late_1");
        await server.WaitAssertion(() =>
        {
            ticker.MakeJoinGame(firstLate, EntityUid.Invalid);
            Assert.That(Team(pair, firstLate), Is.EqualTo(OtherTeam(startingTeam)));
        });
        var reconnected = await AddSession(pair, remainingTeammate.Name);
        await server.WaitAssertion(() =>
        {
            Assert.That(reconnected.UserId, Is.EqualTo(remainingTeammate.UserId));
            Assert.That(rule.Players, Does.Not.ContainKey(reconnected.UserId));
            Assert.That(server.EntMan.EntityExists(rebalancedBody), Is.False);
            ticker.MakeJoinGame(reconnected, EntityUid.Invalid);
            Assert.That(reconnected.AttachedEntity, Is.Not.Null.And.Not.EqualTo(rebalancedBody));
            Assert.That(server.EntMan.EntityQuery<MindComponent>(includePaused: true)
                .Count(mind => mind.OriginalOwnerUserId == reconnected.UserId), Is.EqualTo(1));
        });

        // With two on one side and one on the other, the next join restores 2:2.
        var secondLate = await AddSession(pair, "ctf_late_2");
        await server.WaitAssertion(() =>
        {
            var expected = Team(pair, firstLate) == Team(pair, reconnected) ? startingTeam : OtherTeam(startingTeam);
            ticker.MakeJoinGame(secondLate, EntityUid.Invalid);
            Assert.That(Team(pair, secondLate), Is.EqualTo(expected));
            Assert.That(Team(pair, carrier), Is.EqualTo(startingTeam));
            Assert.That(server.System<HandsSystem>().IsHolding(carrierBody, opponentFlag), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LastCarrierWaitsForReconnectAndWinsByForfeit()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var opponent = (await StartMatch(pair, 1)).Single();
        var carrier = pair.Player!;
        var body = carrier.AttachedEntity!.Value;
        var team = Team(pair, carrier);
        var home = GetHome(pair, team);
        var flag = GetHome(pair, OtherTeam(team)).Comp.Flag;
        var rule = GetRule(pair);
        await server.WaitAssertion(() => GrabFlag(pair, body, flag));

        await server.RemoveDummySession(opponent);
        await pair.RunTicksSync(Ticks(pair, TimeSpan.Zero));
        await server.WaitAssertion(() =>
        {
            Assert.That(rule.ForfeitAt, Is.Not.Null);
            Assert.That(rule.ReconnectGrace, Is.EqualTo(TimeSpan.FromSeconds(60)));
            MoveTo(pair, body, home);
            Use(pair, body, home);
            Assert.That(home.Comp.Score, Is.Zero);
            Assert.That(server.System<HandsSystem>().IsHolding(body, flag), Is.True);
            Assert.That(Team(pair, carrier), Is.EqualTo(team));
        });

        var ticker = server.System<GameTicker>();
        var returned = await AddSession(pair, opponent.Name);
        await server.WaitPost(() => ticker.MakeJoinGame(returned, EntityUid.Invalid));
        await pair.RunTicksSync(Ticks(pair, TimeSpan.Zero));
        await server.WaitAssertion(() =>
        {
            Assert.That(returned.UserId, Is.EqualTo(opponent.UserId));
            Assert.That(Team(pair, returned), Is.EqualTo(OtherTeam(team)));
            Assert.That(rule.ForfeitAt, Is.Null);
            Use(pair, body, home);
            Assert.That(home.Comp.Score, Is.EqualTo(1), "Returning opposition makes the held flag capturable again.");
        });

        await server.RemoveDummySession(returned);
        await WaitForForfeit(pair, rule);
        await server.WaitAssertion(() =>
        {
            Assert.That(server.System<GameTicker>().RunLevel, Is.EqualTo(GameRunLevel.PostRound));
            Assert.That(rule.ForfeitWinner, Is.EqualTo(team));
            Assert.That(home.Comp.Score, Is.EqualTo(1));
            var teamName = Loc.GetString(team == CaptureTheFlagTeam.Red ? "ctf-team-red" : "ctf-team-blue");
            Assert.That(GetRoundEndReport(pair), Does.Contain(Loc.GetString("ctf-round-forfeit", ("team", teamName))));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task EstablishedMatchIsAbandonedWhenBothTeamsLeave()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        var opponent = (await StartMatch(pair, 1)).Single();
        var rule = GetRule(pair);

        await server.RemoveDummySession(opponent);
        await server.WaitPost(() => server.PlayerMan.SetAttachedEntity(pair.Player!, null));
        await WaitForForfeit(pair, rule);
        await server.WaitAssertion(() =>
        {
            Assert.That(server.System<GameTicker>().RunLevel, Is.EqualTo(GameRunLevel.PostRound));
            Assert.That(rule.ForfeitWinner, Is.Null);
            Assert.That(GetRoundEndReport(pair), Does.Contain(Loc.GetString("ctf-round-abandoned")));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ForcedSoloPracticeDoesNotForfeit()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        await StartMatch(pair, 0, force: true);
        var rule = GetRule(pair);

        await pair.RunTicksSync(Ticks(pair, rule.ReconnectGrace));
        await server.WaitAssertion(() =>
        {
            Assert.That(server.System<GameTicker>().RunLevel, Is.EqualTo(GameRunLevel.InRound));
            Assert.That(rule.ForfeitAt, Is.Null);
            Assert.That(rule.Players, Has.Count.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PostRoundLobbyPlayerJoinsAsAnObserver()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        await StartMatch(pair, 1);
        var player = pair.Player!;
        await server.WaitAssertion(() =>
            server.System<MobStateSystem>().ChangeMobState(player.AttachedEntity!.Value, MobState.Dead));
        await pair.RunTicksSync(Ticks(pair, TimeSpan.Zero));
        await pair.Client.WaitAssertion(() =>
            Assert.That(GetLobbyRespawnButton(pair).Visible, Is.False));
        var late = await AddSession(pair, "ctf_postround_viewer");
        await server.WaitAssertion(() =>
        {
            var ticker = server.System<GameTicker>();
            var rule = GetRule(pair);
            ticker.EndRound();
            Assert.That(rule.Finished, Is.True);
            Assert.That(late.AttachedEntity, Is.Null);
            ticker.MakeJoinGame(late, EntityUid.Invalid);
            Assert.That(server.EntMan.HasComponent<GhostComponent>(late.AttachedEntity), Is.True);
            Assert.That(rule.Players, Does.Not.ContainKey(late.UserId));
        });
        await pair.RunTicksSync(Ticks(pair, TimeSpan.Zero));
        await pair.Client.WaitAssertion(() =>
            Assert.That(GetLobbyRespawnButton(pair).Visible, Is.True));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AnUnreadyPlayerCannotStartAMatch()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var server = pair.Server;
        await AddSession(pair, "ctf_unready");
        server.CfgMan.SetCVar(CCVars.GameLobbyFallbackEnabled, true);
        server.CfgMan.SetCVar(CCVars.GameLobbyFallbackPreset, "Extended");

        await server.WaitAssertion(() =>
        {
            var ticker = server.System<GameTicker>();
            ticker.SetGamePreset("ctf", resetDelay: 1);
            ticker.ToggleReady(pair.Player!, true);
            Assert.That(ticker.ReadyPlayerCount(), Is.EqualTo(1));
            ticker.StartRound();
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.PreRoundLobby));
            Assert.That(server.EntMan.EntityQuery<CaptureTheFlagBodyComponent>(), Is.Empty);
            Assert.That(server.EntMan.EntityQuery<CaptureTheFlagBaseComponent>(includePaused: true), Is.Empty);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task TimeLimitFinishesUnlessWaitingForReconnect(bool reconnectGrace)
    {
        const string shortRule = """
            - type: entity
              id: CaptureTheFlagRule
              parent: BaseGameRule
              components:
              - type: GameRule
                minPlayers: 2
              - type: CaptureTheFlagRule
                matchDuration: 2
            """;

        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Destructive = true });
        var server = pair.Server;
        await server.WaitPost(() =>
        {
            var prototypes = server.ResolveDependency<IPrototypeManager>();
            var changed = new Dictionary<Type, HashSet<string>>();
            prototypes.LoadString(shortRule, overwrite: true, changed: changed);
            prototypes.ReloadPrototypes(changed);
        });

        var opponent = (await StartMatch(pair, 1)).Single();
        var rule = GetRule(pair);
        Assert.That(rule.MatchDuration, Is.EqualTo(TimeSpan.FromSeconds(2)));
        if (reconnectGrace)
        {
            var player = pair.Player!;
            await server.RemoveDummySession(opponent);
            await server.WaitAssertion(() =>
            {
                server.CfgMan.SetCVar(CCVars.GhostRespawnDelay, 0);
                server.System<MobStateSystem>().ChangeMobState(player.AttachedEntity!.Value, MobState.Dead);
            });
            await pair.RunTicksSync(Ticks(pair, rule.RespawnDelay));
            await pair.Client.WaitAssertion(() =>
            {
                AssertRespawnLabel(pair, 0);
                Assert.That(GetLobbyRespawnButton(pair).Visible, Is.False);
                pair.Client.EntMan.EntityNetManager!.SendSystemNetworkMessage(new GhostRespawnLobbyRequest());
            });
            await pair.RunTicksSync(3);
            await server.WaitAssertion(() =>
            {
                Assert.That(server.System<GameTicker>().RunLevel, Is.EqualTo(GameRunLevel.InRound));
                Assert.That(server.EntMan.HasComponent<GhostComponent>(player.AttachedEntity), Is.True);
            });
            await WaitForForfeit(pair, rule);
            await pair.Client.WaitAssertion(() => Assert.That(GetLobbyRespawnButton(pair).Visible, Is.True));
        }
        else
        {
            await pair.RunTicksSync(Ticks(pair, rule.MatchDuration));
        }
        await server.WaitAssertion(() =>
        {
            Assert.That(server.System<GameTicker>().RunLevel, Is.EqualTo(GameRunLevel.PostRound));
            if (!reconnectGrace)
                Assert.That(GetRoundEndReport(pair), Does.Contain(Loc.GetString("ctf-round-draw")));
        });
        await pair.CleanReturnAsync();
    }

    private static async Task<ICommonSession[]> StartMatch(TestPair pair, int dummyCount, bool force = false, string? dummySpecies = null,
        string map = "CaptureTheFlagArena")
    {
        var server = pair.Server;
        // The integration loop does not run the round intro's rendered frame callback.
        await pair.Client.WaitPost(() => pair.Client.CfgMan.SetCVar(GoobCVars.RoundIntroEnabled, false));
        server.CfgMan.SetCVar(CCVars.GridFill, true);
        var dummies = new ICommonSession[dummyCount];
        for (var i = 0; i < dummyCount; i++)
            dummies[i] = await AddSession(pair, $"ctf_player_{i}");

        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(CCVars.GameMap, map);
            if (dummySpecies != null)
            {
                var preferences = server.ResolveDependency<IServerPreferencesManager>();
                foreach (var dummy in dummies)
                    preferences.SetProfile(dummy.UserId, 0, HumanoidCharacterProfile.DefaultWithSpecies(dummySpecies)).Wait();
            }

            var ticker = server.System<GameTicker>();
            var preset = ticker.FindGamePreset("ctf");
            Assert.That(preset?.ID, Is.EqualTo("CaptureTheFlag"));
            Assert.That(preset!.MinPlayers, Is.EqualTo(2));
            ticker.SetGamePreset(preset, resetDelay: 1);
            ticker.ToggleReadyAll(true);
            ticker.StartRound(force);
            Assert.That(ticker.CurrentPreset?.ID, Is.EqualTo(preset.ID));
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
        });
        await pair.RunTicksSync(5);
        return dummies;
    }

    private static Task SetPlayerSpecies(TestPair pair, string species)
    {
        var server = pair.Server;
        return server.WaitPost(() => server.ResolveDependency<IServerPreferencesManager>()
            .SetProfile(pair.Player!.UserId, 0, HumanoidCharacterProfile.DefaultWithSpecies(species)).Wait());
    }

    private static async Task<ICommonSession> AddSession(TestPair pair, string name)
    {
        var session = await pair.Server.AddDummySession(name);
        await pair.Server.WaitPost(() =>
        {
            if (session.Status == SessionStatus.Connected)
                pair.Server.PlayerMan.JoinGame(session);
        });
        await pair.RunTicksSync(5);
        return session;
    }

    private static int Ticks(TestPair pair, TimeSpan time)
    {
        var deadline = time + CaptureTheFlagRuleSystem.ClockInterval;
        return (int) Math.Ceiling(pair.Server.Timing.TickRate * deadline.TotalSeconds) + 2;
    }

    private static Task AdvanceMatch(TestPair pair, double seconds)
    {
        return pair.RunTicksSync(Ticks(pair, TimeSpan.FromSeconds(seconds)));
    }

    private static async Task WaitForForfeit(TestPair pair, CaptureTheFlagRuleComponent rule)
    {
        await AdvanceMatch(pair, 1);
        var remaining = TimeSpan.Zero;
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(rule.ForfeitAt, Is.Not.Null);
            remaining = rule.ForfeitAt!.Value - pair.Server.Timing.CurTime;
        });
        await pair.RunTicksSync(Ticks(pair, remaining + CaptureTheFlagRuleSystem.ClockInterval));
        await pair.RunUntilSynced();
    }

    private static CaptureTheFlagScoreboard? GetScoreboard(TestPair pair)
    {
        var ui = pair.Client.ResolveDependency<IUserInterfaceManager>();
        return ui.GetActiveUIWidgetOrNull<GhostGui>()?.Parent?.Children.OfType<CaptureTheFlagScoreboard>().SingleOrDefault();
    }

    private static void AssertScoreboard(TestPair pair, int red, int blue, int tier)
    {
        var scoreboard = GetScoreboard(pair);
        Assert.That(scoreboard, Is.Not.Null);
        var labels = scoreboard!.Children.Single().Children.OfType<BoxContainer>().Single()
            .Children.OfType<Label>().Select(label => label.Text);
        var team = Team(pair, pair.Player!);
        var redText = Loc.GetString("ctf-hud-red", ("score", red));
        var blueText = Loc.GetString("ctf-hud-blue", ("score", blue));
        Assert.That(labels, Is.EqualTo(new[]
        {
            team == CaptureTheFlagTeam.Red ? Loc.GetString("ctf-hud-yours", ("team", redText)) : redText,
            team == CaptureTheFlagTeam.Blue ? Loc.GetString("ctf-hud-yours", ("team", blueText)) : blueText,
            Loc.GetString("ctf-hud-tier", ("tier", tier)),
        }));
    }

    private static Verb[] GetKitVerbs(TestPair pair, EntityUid player, EntityUid supply)
    {
        return pair.Server.System<SharedVerbSystem>().GetLocalVerbs(supply, player, typeof(Verb))
            .Where(verb => verb.Category?.Text == Loc.GetString("ctf-equipment-menu"))
            .ToArray();
    }

    private static void AssertRespawnLabel(TestPair pair, int? seconds)
    {
        var scoreboard = GetScoreboard(pair);
        Assert.That(scoreboard, Is.Not.Null);
        var countdown = scoreboard!.Children.Single().Children.OfType<Label>().Last();
        Assert.That(countdown.Visible, Is.EqualTo(seconds != null));
        if (seconds is { } time)
            Assert.That(countdown.Text, Is.EqualTo(time == 0 ? Loc.GetString("ctf-hud-respawn-waiting") :
                Loc.GetString("ctf-hud-respawn", ("seconds", time))));
    }

    private static Button GetLobbyRespawnButton(TestPair pair)
    {
        var ui = pair.Client.ResolveDependency<IUserInterfaceManager>();
        var ghostGui = ui.GetActiveUIWidgetOrNull<GhostGui>()!;
        return ghostGui.FindControl<Button>("ReturnToRoundButton");
    }

    private static int CountPrototype(TestPair pair, string id)
    {
        return pair.Server.EntMan.EntityQuery<MetaDataComponent>().Count(c => c.EntityPrototype?.ID == id);
    }

    private static string GetRoundEndReport(TestPair pair)
    {
        var report = new RoundEndTextAppendEvent();
        pair.Server.EntMan.EventBus.RaiseEvent(EventSource.Local, report);
        return report.Text;
    }

    private static string ReserveAmmoText(TestPair pair, EntProtoId magazine)
    {
        var name = pair.Server.ResolveDependency<IPrototypeManager>().Index(magazine).Name;
        return Loc.GetString("ctf-reserve-ammo", ("magazine", name));
    }

    private static void AssertSpareMagazines(TestPair pair, EntityUid player, string prototype, int magazines, int rounds)
    {
        var server = pair.Server;
        Assert.That(server.System<InventorySystem>().TryGetSlotEntity(player, "back", out var backpack), Is.True);
        var guns = server.System<SharedGunSystem>();
        var ammo = server.EntMan.EntityQuery<MetaDataComponent, TransformComponent>()
            .Where(item => item.Item2.ParentUid == backpack && item.Item1.EntityPrototype?.ID == prototype)
            .Select(item => guns.GetAmmoCount(item.Item1.Owner))
            .ToArray();
        Assert.That(ammo, Has.Length.EqualTo(magazines), prototype);
        Assert.That(ammo, Is.All.EqualTo(rounds), prototype);
    }

    private static void AssertArenaGunUse(TestPair pair, EntityUid oni, string prototype, string magazine, int rounds)
    {
        var entities = pair.Server.EntMan;
        var guns = pair.Server.System<SharedGunSystem>();
        var startingPistol = prototype == "CaptureTheFlagPistolMk58";
        var arena = GetRule(pair).Grid;
        var query = entities.AllEntityQueryEnumerator<GunComponent, MetaDataComponent, TransformComponent>();
        var issued = 0;
        while (query.MoveNext(out var uid, out var gun, out var metadata, out var transform))
        {
            if (metadata.EntityPrototype?.ID != prototype || transform.GridUid != arena)
                continue;

            var restrictions = entities.GetComponent<RestrictGunshotsByUserTagComponent>(uid);
            Assert.That(restrictions.DoesntContain.Any(tag => tag.Id == "Oni"), Is.False, metadata.EntityPrototype.ID);
            Assert.That(guns.GetAmmoCount(uid), Is.EqualTo(rounds), prototype);
            var loaded = guns.GetMagazineEntity(uid);
            Assert.That(loaded, Is.Not.Null);
            Assert.That(entities.GetComponent<MetaDataComponent>(loaded!.Value).EntityPrototype?.ID, Is.EqualTo(magazine));
            if (startingPistol)
            {
                Assert.That(gun.FireRate, Is.EqualTo(4f));
                var shot = new ShotAttemptedEvent { User = oni, Used = (uid, gun) };
                entities.EventBus.RaiseLocalEvent(uid, ref shot);
                Assert.That(shot.Cancelled, Is.False);
            }
            issued++;
        }

        Assert.That(issued, Is.EqualTo(startingPistol ? 2 : 1), "Check every issued copy of the weapon.");
        var ordinaryGun = entities.SpawnAttachedTo(startingPistol ? "WeaponPistolMk58" : prototype, Coordinates(pair, oni));
        if (startingPistol)
            Assert.That(entities.GetComponent<GunComponent>(ordinaryGun).FireRate, Is.EqualTo(5f));
        Assert.That(entities.GetComponent<RestrictGunshotsByUserTagComponent>(ordinaryGun).DoesntContain.Any(tag => tag.Id == "Oni"));
        var ordinaryShot = new ShotAttemptedEvent { User = oni, Used = (ordinaryGun, entities.GetComponent<GunComponent>(ordinaryGun)) };
        entities.EventBus.RaiseLocalEvent(ordinaryGun, ref ordinaryShot);
        Assert.That(ordinaryShot.Cancelled, Is.True, "The ordinary gun still excludes Oni.");
        entities.DeleteEntity(ordinaryGun);
    }

    private static CaptureTheFlagRuleComponent GetRule(TestPair pair)
    {
        return pair.Server.EntMan.EntityQuery<CaptureTheFlagRuleComponent>().Single();
    }

    private static CaptureTheFlagTeam Team(TestPair pair, ICommonSession session)
    {
        return GetRule(pair).Players[session.UserId].Team;
    }

    private static CaptureTheFlagTeam OtherTeam(CaptureTheFlagTeam team)
    {
        return team == CaptureTheFlagTeam.Red ? CaptureTheFlagTeam.Blue : CaptureTheFlagTeam.Red;
    }

    private static Entity<CaptureTheFlagBaseComponent> GetHome(TestPair pair, CaptureTheFlagTeam team)
    {
        var uid = GetRule(pair).Homes[team];
        return (uid, pair.Server.EntMan.GetComponent<CaptureTheFlagBaseComponent>(uid));
    }

    private static void AssertUniform(TestPair pair, EntityUid actor, string prototype)
    {
        Assert.That(pair.Server.System<InventorySystem>().TryGetSlotEntity(actor, "jumpsuit", out var equipment), Is.True);
        Assert.That(pair.Server.EntMan.GetComponent<MetaDataComponent>(equipment!.Value).EntityPrototype?.ID, Is.EqualTo(prototype));
    }

    private static void GrabFlag(TestPair pair, EntityUid actor, EntityUid flag)
    {
        MoveTo(pair, actor, flag);
        var hands = pair.Server.System<HandsSystem>();
        if (!hands.TryGetEmptyHand(actor, out var hand))
        {
            Assert.That(hands.TryDrop(actor, hands.GetActiveItem(actor)!.Value), Is.True);
            Assert.That(hands.TryGetEmptyHand(actor, out hand), Is.True);
        }

        hands.TrySetActiveHand(actor, hand);
        Assert.That(pair.Server.System<SharedInteractionSystem>().InteractHand(actor, flag), Is.True);
        Assert.That(hands.IsHolding(actor, flag), Is.True);
    }

    private static void SetActiveItem(TestPair pair, EntityUid actor, EntityUid item)
    {
        var hands = pair.Server.System<HandsSystem>();
        Assert.That(hands.IsHolding(actor, item, out var hand), Is.True);
        hands.TrySetActiveHand(actor, hand);
    }

    private static void Capture(TestPair pair, EntityUid actor, Entity<CaptureTheFlagBaseComponent> enemy,
        Entity<CaptureTheFlagBaseComponent> home)
    {
        GrabFlag(pair, actor, enemy.Comp.Flag);
        MoveTo(pair, actor, home);
        Use(pair, actor, home);
    }

    private static void Use(TestPair pair, EntityUid actor, EntityUid target)
    {
        var interaction = pair.Server.System<SharedInteractionSystem>();
        if (pair.Server.System<HandsSystem>().TryGetActiveItem(actor, out var item))
            interaction.InteractUsing(actor, item.Value, target, Coordinates(pair, target));
        else
            interaction.InteractHand(actor, target);
    }

    private static EntityCoordinates Coordinates(TestPair pair, EntityUid entity)
    {
        return pair.Server.EntMan.GetComponent<TransformComponent>(entity).Coordinates;
    }

    private static void MoveTo(TestPair pair, EntityUid body, EntityUid target, float xOffset = 0f)
    {
        var targetPosition = Coordinates(pair, target);
        pair.Server.System<SharedTransformSystem>().SetCoordinates(body,
            new EntityCoordinates(targetPosition.EntityId, targetPosition.Position + new Vector2(xOffset, -0.25f)));
    }
}
