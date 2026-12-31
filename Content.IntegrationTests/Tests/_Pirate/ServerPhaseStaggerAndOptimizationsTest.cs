// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Goobstation.Shared.Overlays;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Server.Radiation.Components;
using Content.Server.Radiation.Systems;
using Content.Server.Shadowkin;
using Content.Server.Turrets;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.EntitySystems;
using Content.Shared.Body.Components;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Power.Components;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Radiation.Components;
using Content.Shared.Shadowkin;
using Content.Shared.Turrets;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._Pirate;

public sealed class TestGasOverlayObserverSystem : EntitySystem
{
    public bool Recording;
    public int TotalEvents;
    public int EmptyEvents;
    public int TotalChunkEntries;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<SharedGasTileOverlaySystem.GasOverlayUpdateEvent>(OnGasOverlayUpdate);
    }

    public void Reset()
    {
        TotalEvents = 0;
        EmptyEvents = 0;
        TotalChunkEntries = 0;
    }

    private void OnGasOverlayUpdate(SharedGasTileOverlaySystem.GasOverlayUpdateEvent ev)
    {
        if (!Recording)
            return;

        TotalEvents++;
        var count = 0;
        foreach (var list in ev.UpdatedChunks.Values)
            count += list.Count;
        foreach (var set in ev.RemovedChunks.Values)
            count += set.Count;

        TotalChunkEntries += count;
        if (count == 0)
            EmptyEvents++;
    }
}

[TestFixture]
public sealed class ServerPhaseStaggerAndOptimizationsTest
{
    private static void FillFloor(SharedMapSystem mapSys, TestMapData map, int minX, int maxX, int minY, int maxY)
    {
        for (var x = minX; x <= maxX; x++)
        {
            for (var y = minY; y <= maxY; y++)
                mapSys.SetTile(map.Grid.Owner, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);
        }
    }

    [Test]
    public async Task BodySystemsPhaseStaggerDistributesTicksAndPreservesOrder()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var mobs = new List<EntityUid>(30);

        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            for (var i = 0; i < 30; i++)
                mobs.Add(em.SpawnAttachedTo("MobHuman", map.GridCoords));
        });

        // Allow BloodstreamSystem's post-MapInit stagger pass to drain.
        await pair.RunTicksSync(2);

        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var body = server.System<SharedBodySystem>();
            var respTicks = new HashSet<long>();
            var metabTicks = new HashSet<long>();
            var bloodTicks = new HashSet<long>();
            var thermTicks = new HashSet<long>();

            foreach (var mob in mobs)
            {
                var resp = em.GetComponent<RespiratorComponent>(mob);
                var blood = em.GetComponent<BloodstreamComponent>(mob);
                var therm = em.GetComponent<ThermalRegulatorComponent>(mob);
                respTicks.Add(resp.NextUpdate.Ticks);
                bloodTicks.Add(blood.NextUpdate.Ticks);
                thermTicks.Add(therm.NextUpdate.Ticks);

                var respPhase = resp.NextUpdate.Ticks % TimeSpan.TicksPerSecond;
                foreach (var lung in body.GetBodyOrganEntityComps<LungComponent>(mob))
                {
                    var metab = em.GetComponent<MetabolizerComponent>(lung.Owner);
                    metabTicks.Add(metab.NextUpdate.Ticks);
                    var metabPhase = metab.NextUpdate.Ticks % TimeSpan.TicksPerSecond;
                    Assert.That(metabPhase, Is.EqualTo(respPhase),
                        "Lung metabolizer and respirator on the same body must share the same sub-second phase.");
                }
            }

            Assert.That(respTicks.Count, Is.GreaterThanOrEqualTo(15), "Respirators should be staggered across ticks.");
            Assert.That(metabTicks.Count, Is.GreaterThanOrEqualTo(15), "Metabolizers should be staggered across ticks.");
            Assert.That(bloodTicks.Count, Is.GreaterThanOrEqualTo(15), "Bloodstreams should be staggered across ticks.");
            Assert.That(thermTicks.Count, Is.GreaterThanOrEqualTo(15), "ThermalRegulators should be staggered across ticks.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ReinsertedLungRejoinsBreathingPhaseWithoutAnEarlyTick()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var timing = server.ResolveDependency<IGameTiming>();
        EntityUid human = default;
        await server.WaitAssertion(() => human = em.SpawnAttachedTo("MobHuman", map.GridCoords));

        await pair.RunSeconds(0.5f);

        await server.WaitAssertion(() =>
        {
            var body = server.System<SharedBodySystem>();
            var metabolizer = server.System<MetabolizerSystem>();
            var chest = body.GetBodyChildrenOfType(human, BodyPartType.Chest).Single().Id;
            var (lung, organ) = body.GetPartOrgans(chest).Single(o => o.Component.SlotId == "lungs");
            var metabolism = em.GetComponent<MetabolizerComponent>(lung);
            var respirator = em.GetComponent<RespiratorComponent>(human);
            var interval = metabolism.AdjustedUpdateInterval;
            var offset = metabolizer.GetBodyPhaseOffset(human, interval);
            var earliest = timing.CurTime + interval - offset;

            Assert.That(body.RemoveOrgan(lung), Is.True);
            Assert.That(body.InsertOrgan(chest, lung, organ.SlotId), Is.True);

            Assert.That(metabolism.NextUpdate, Is.GreaterThanOrEqualTo(earliest));
            Assert.That(metabolism.NextUpdate, Is.LessThan(earliest + interval));
            Assert.That((metabolism.NextUpdate - respirator.NextUpdate).Ticks % interval.Ticks, Is.Zero);

            em.RemoveComponent<RespiratorComponent>(human);
            Assert.That(metabolizer.GetBodyPhaseOffset(human, interval), Is.EqualTo(offset),
                "Removing a respirator must not reassign the other systems' phase on a living body.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ShadowkinLightExposureMatchesExactThresholdsWithWallsAndMixedLights()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        EntityUid mob = default;
        EntityUid occludedBright = default;
        EntityCoordinates mobCoords = default;
        var dimLights = new List<EntityUid>();

        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var system = server.System<ShadowkinLightSystem>();
            var lights = server.System<SharedPointLightSystem>();
            FillFloor(server.System<SharedMapSystem>(), map, -3, 4, -1, 1);
            mobCoords = new EntityCoordinates(map.Grid.Owner, 0.5f, 0.5f);
            mob = em.SpawnAttachedTo("MobShadowkin", mobCoords);
            var shadowkin = em.GetComponent<ShadowkinComponent>(mob);

            void Check(ShadowkinLightState expected)
            {
                shadowkin.NextLightUpdate = TimeSpan.MinValue;
                system.Update(0f);
                Assert.That(shadowkin.LightState, Is.EqualTo(expected));
                Assert.That(em.HasComponent<NightVisionComponent>(mob), Is.EqualTo(expected == ShadowkinLightState.Dark));
            }

            Check(ShadowkinLightState.Dark);

            // Spawn 15 very dim lights that sum well below the minimum threshold (0.7),
            // leaving room for the later 0.737 unoccluded dim light to stay inside Low ([0.7, 0.8)).
            var dimCoords = new EntityCoordinates(map.Grid.Owner, -1.5f, 0.5f);
            for (var i = 0; i < 15; i++)
            {
                var l = em.SpawnAttachedTo(null, dimCoords);
                lights.EnsureLight(l);
                lights.SetRadius(l, 6f);
                lights.SetColor(l, Color.White);
                lights.SetEnergy(l, 0.002f);
                dimLights.Add(l);
            }

            Check(ShadowkinLightState.Dark);

            // Place an anchored wall on tile (1, 0) and a bright light on tile (2, 0) behind it.
            var wall = em.SpawnAttachedTo("WallSolid", new EntityCoordinates(map.Grid.Owner, 1.5f, 0.5f));
            Assert.That(em.GetComponent<TransformComponent>(wall).Anchored, Is.True);
            occludedBright = em.SpawnAttachedTo(null, new EntityCoordinates(map.Grid.Owner, 2.5f, 0.5f));
            lights.EnsureLight(occludedBright);
            lights.SetRadius(occludedBright, 10f);
            lights.SetColor(occludedBright, Color.White);
            lights.SetEnergy(occludedBright, 5f);
        });

        // Allow OccluderSystem to index the newly spawned WallSolid before raycasting.
        await pair.RunTicksSync(2);

        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var system = server.System<ShadowkinLightSystem>();
            var lights = server.System<SharedPointLightSystem>();
            var shadowkin = em.GetComponent<ShadowkinComponent>(mob);

            void Check(ShadowkinLightState expected)
            {
                shadowkin.NextLightUpdate = TimeSpan.MinValue;
                system.Update(0f);
                Assert.That(shadowkin.LightState, Is.EqualTo(expected));
                Assert.That(em.HasComponent<NightVisionComponent>(mob), Is.EqualTo(expected == ShadowkinLightState.Dark));
            }

            // Occluded bright light + tiny unoccluded lights still must stay Dark.
            Check(ShadowkinLightState.Dark);

            // Place an unoccluded dim light on the mob's side of the wall:
            // 0.78 * (1 - 1/36)^2 ≈ 0.737, inside [0.7, 0.8) = Low.
            var unoccludedDim = em.SpawnAttachedTo(null, new EntityCoordinates(map.Grid.Owner, -0.5f, 0.5f));
            lights.EnsureLight(unoccludedDim);
            lights.SetRadius(unoccludedDim, 6f);
            lights.SetColor(unoccludedDim, Color.White);
            lights.SetEnergy(unoccludedDim, 0.78f);

            // Early exit must NOT skip the unoccluded dim light after the brighter occluded light fails raycast.
            Check(ShadowkinLightState.Low);

            // Add an unoccluded overhead bright light to saturate past the Extreme threshold (10).
            var overhead = em.SpawnAttachedTo(null, mobCoords);
            lights.EnsureLight(overhead);
            lights.SetRadius(overhead, 6f);
            lights.SetColor(overhead, Color.White);
            lights.SetEnergy(overhead, 11f);

            Check(ShadowkinLightState.Extreme);

            foreach (var l in dimLights)
                lights.SetEnabled(l, false);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RadiationZeroSourcesClearsAndGridcastMatchesWallBlocking()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var radSys = server.System<RadiationSystem>();

        EntityUid source = default, receiver = default;
        var unblocked = 0f;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            FillFloor(server.System<SharedMapSystem>(), map, -1, 4, -1, 1);

            source = em.SpawnAttachedTo(null, new EntityCoordinates(map.Grid.Owner, 0.5f, 0.5f));
            var srcComp = em.EnsureComponent<RadiationSourceComponent>(source);
            srcComp.Enabled = true;
            srcComp.Intensity = 4f;

            receiver = em.SpawnAttachedTo(null, new EntityCoordinates(map.Grid.Owner, 3.5f, 0.5f));
            em.EnsureComponent<RadiationReceiverComponent>(receiver);

            radSys.Update(radSys.GridcastUpdateRate + 0.01f);
            unblocked = em.GetComponent<RadiationReceiverComponent>(receiver).CurrentRadiation;
            Assert.That(unblocked, Is.GreaterThan(0.5f));

            // Place a radiation-blocking wall on tile (1, 0) (WallPlasma has RadiationBlocker resistance: 10).
            var wall = em.SpawnAttachedTo("WallPlasma", new EntityCoordinates(map.Grid.Owner, 1.5f, 0.5f));
            Assert.That(em.GetComponent<TransformComponent>(wall).Anchored, Is.True);
            Assert.That(em.HasComponent<RadiationGridResistanceComponent>(map.Grid.Owner), Is.True);
        });

        await pair.RunTicksSync(2);

        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            radSys.Update(radSys.GridcastUpdateRate + 0.01f);
            var blocked = em.GetComponent<RadiationReceiverComponent>(receiver).CurrentRadiation;
            Assert.That(blocked, Is.LessThan(unblocked), "Radiation blocker should attenuate ray intensity.");

            // Disable all sources and verify zero-source fast path clears CurrentRadiation to 0.
            var srcQuery = em.EntityQueryEnumerator<RadiationSourceComponent>();
            while (srcQuery.MoveNext(out _, out var src))
                src.Enabled = false;

            radSys.Update(radSys.GridcastUpdateRate + 0.01f);
            Assert.That(em.GetComponent<RadiationReceiverComponent>(receiver).CurrentRadiation, Is.EqualTo(0f));
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task GasOverlayInvalidationsUseOneBitPerTileAcrossChunkBoundaries()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var uid = server.EntMan.SpawnAttachedTo(null, map.GridCoords);
            var masks = server.EntMan.AddComponent<GasTileOverlayComponent>(uid).InvalidTileMasks;
            var overlay = server.System<GasTileOverlaySystem>();
            Assert.That(SharedGasTileOverlaySystem.ChunkSize, Is.EqualTo(8));

            for (var y = -8; y < 0; y++)
            for (var x = -8; x < 0; x++)
            {
                var tile = new Vector2i(x, y);
                overlay.Invalidate(uid, tile);
                overlay.Invalidate(uid, tile);
            }

            foreach (var n in new[] { -9, 0, 7, 8 })
                overlay.Invalidate(uid, new Vector2i(n, n));

            overlay.Invalidate(uid, new Vector2i(-1, 8));
            Assert.That(masks, Has.Count.EqualTo(5));
            Assert.That(masks[new Vector2i(-1, 1)], Is.EqualTo(1UL << 7));
            Assert.That(masks[new Vector2i(-2, -2)], Is.EqualTo(1UL << 63));
            Assert.That(masks[new Vector2i(-1, -1)], Is.EqualTo(ulong.MaxValue));
            Assert.That(masks[Vector2i.Zero], Is.EqualTo(1UL | (1UL << 63)));
            Assert.That(masks[new Vector2i(1, 1)], Is.EqualTo(1UL));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task GasTileOverlaySkipsEmptyPacketsAndSendsOnChange()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var client = pair.Client;
        EntityUid gridUid = default;
        var observer = client.System<TestGasOverlayObserverSystem>();
        var origPvs = server.CfgMan.GetCVar(CVars.NetPVS);

        try
        {
            await server.WaitAssertion(() =>
            {
                server.CfgMan.SetCVar(CVars.NetPVS, true);
                server.System<SharedMapSystem>().CreateMap(out var mapId);
                var path = new ResPath("Maps/Test/Breathing/3by3-20oxy-80nit.yml");
                Assert.That(server.System<MapLoaderSystem>().TryLoadGrid(mapId, path, out var grid), Is.True);
                gridUid = grid!.Value.Owner;
                var coords = new EntityCoordinates(gridUid, 0.5f, 0.5f);
                var playerMob = server.EntMan.SpawnAttachedTo("MobHuman", coords);
                server.PlayerMan.SetAttachedEntity(pair.Player!, playerMob);
            });

            // Wait for initial overlay chunk sync.
            await pair.RunTicksSync(20);

            await client.WaitPost(() =>
            {
                observer.Reset();
                observer.Recording = true;
            });

            // Quiet window: no gas changes -> zero empty GasOverlayUpdateEvent packets.
            await pair.RunTicksSync(40);

            await client.WaitAssertion(() =>
            {
                Assert.That(observer.EmptyEvents, Is.EqualTo(0),
                    $"Expected no empty GasOverlayUpdateEvent packets during quiet ticks, got {observer.EmptyEvents}/{observer.TotalEvents}.");
                observer.Reset();
            });

            // Inject visible plasma gas into the player's tile and confirm the client receives the update.
            await server.WaitAssertion(() =>
            {
                var atmos = server.System<AtmosphereSystem>();
                var overlay = server.System<GasTileOverlaySystem>();
                var mix = atmos.GetTileMixture(gridUid, null, Vector2i.Zero, excite: true);
                Assert.That(mix, Is.Not.Null);
                mix!.SetMoles(Gas.Plasma, 10f);
                overlay.Invalidate(gridUid, Vector2i.Zero);
            });

            await pair.RunTicksSync(30);

            await client.WaitAssertion(() =>
            {
                Assert.That(observer.TotalChunkEntries, Is.GreaterThan(0),
                    "Expected client to receive GasOverlayUpdateEvent with updated plasma chunk.");
                Assert.That(observer.EmptyEvents, Is.EqualTo(0));
            });

            // Pirate: an already visible gas must also disappear when it falls below the threshold.
            await server.WaitAssertion(() =>
            {
                var overlay = server.System<GasTileOverlaySystem>();
                var component = server.EntMan.GetComponent<GasTileOverlayComponent>(gridUid);
                var mix = server.System<AtmosphereSystem>().GetTileMixture(gridUid, null, Vector2i.Zero, excite: true)!;
                var plasma = System.Array.IndexOf(overlay.VisibleGasId, (int)Gas.Plasma);
                Assert.That(plasma, Is.GreaterThanOrEqualTo(0));
                foreach (var moles in new[] { 10f, 0f, 0f })
                {
                    mix.SetMoles(Gas.Plasma, moles);
                    overlay.Invalidate(gridUid, Vector2i.Zero);
                    overlay.UpdateSessions();
                    overlay.Update(1f);
                    Assert.That(component.InvalidTileMasks, Is.Empty);
                    var entries = new GasChunkEnumerator(component.Chunks[Vector2i.Zero]);
                    Assert.That(entries.MoveNext(out var tile), Is.True);
                    Assert.That((entries.X, entries.Y), Is.EqualTo((0, 0)));
                    Assert.That(tile.Opacity[plasma] > 0, Is.EqualTo(moles > 0));
                }
            });
        }
        finally
        {
            await client.WaitPost(() => observer.Recording = false);
            await server.WaitPost(() => server.CfgMan.SetCVar(CVars.NetPVS, origPvs));
        }

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DeployableTurretDetectsBatteryDrainAndRecharge()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        EntityUid turret = default;

        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var batterySys = server.System<SharedBatterySystem>();
            var turretSys = server.System<DeployableTurretSystem>();

            turret = em.SpawnAttachedTo("WeaponEnergyTurretSecurity", map.GridCoords);
            var bat = em.GetComponent<BatteryComponent>(turret);
            batterySys.SetCharge((turret, bat), bat.MaxCharge);
            turretSys.Update(0.05f);

            var comp = em.GetComponent<DeployableTurretComponent>(turret);
            Assert.That(comp.CurrentState, Is.Not.EqualTo(DeployableTurretState.Disabled));

            batterySys.SetCharge((turret, bat), 0f);
            turretSys.Update(0.05f);
            Assert.That(comp.CurrentState, Is.EqualTo(DeployableTurretState.Disabled));

            batterySys.SetCharge((turret, bat), bat.MaxCharge);
            turretSys.Update(0.05f);
            Assert.That(comp.CurrentState, Is.Not.EqualTo(DeployableTurretState.Disabled));
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task GunAutoFireAndBurstUpdateWorksWithSplitQueries()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        EntityUid autoGun = default;
        EntityUid burstGun = default;
        var autoAmmoBefore = 0;
        var burstAmmoBefore = 0;

        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var gunSys = server.System<GunSystem>();

            autoGun = em.SpawnAttachedTo("WeaponLaserCarbine", map.GridCoords);
            var autoShoot = em.EnsureComponent<AutoShootGunComponent>(autoGun);
            gunSys.SetEnabled((autoGun, autoShoot), true);
            var autoComp = em.GetComponent<GunComponent>(autoGun);
            autoComp.NextFire = TimeSpan.Zero;
            autoComp.ShootCoordinates = new EntityCoordinates(map.Grid.Owner, 3f, 0f);
            autoAmmoBefore = gunSys.GetAmmoCount(autoGun);
            Assert.That(autoAmmoBefore, Is.GreaterThan(0));

            burstGun = em.SpawnAttachedTo("WeaponLaserCarbine", map.GridCoords);
            Assert.That(em.HasComponent<AutoShootGunComponent>(burstGun), Is.False);
            var burstComp = em.GetComponent<GunComponent>(burstGun);
            burstComp.BurstActivated = true;
            burstComp.NextFire = TimeSpan.Zero;
            burstComp.ShootCoordinates = new EntityCoordinates(map.Grid.Owner, 3f, 0f);
            burstAmmoBefore = gunSys.GetAmmoCount(burstGun);
            Assert.That(burstAmmoBefore, Is.GreaterThan(0));
        });

        await server.WaitRunTicks(1);

        await server.WaitAssertion(() =>
        {
            var gunSys = server.System<GunSystem>();

            Assert.That(gunSys.GetAmmoCount(autoGun), Is.EqualTo(autoAmmoBefore - 1),
                "AutoShootGunComponent gun should fire once via split query.");
            Assert.That(gunSys.GetAmmoCount(burstGun), Is.EqualTo(burstAmmoBefore - 1),
                "BurstActivated gun without AutoShootGunComponent should fire once via split query.");
        });

        await pair.CleanReturnAsync();
    }
}
