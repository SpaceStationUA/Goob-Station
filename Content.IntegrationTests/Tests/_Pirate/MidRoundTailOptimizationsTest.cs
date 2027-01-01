// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Chemistry.Components;
using Content.Server.Chemistry.EntitySystems;
using Content.Server.IgnitionSource;
using Content.Server.Materials;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Server.Parallax;
using Content.Server.Spreader;
using Content.Server._Pirate.StarlightSpecies.Pollen;
using Content.Shared._Pirate.StarlightSpecies.Pollen.Components;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.FixedPoint;
using Content.Shared.IgnitionSource;
using Content.Shared.Maps;
using Content.Shared.Materials.OreSilo;
using Content.Shared.NPC;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Parallax.Biomes;
using Content.Shared.Projectiles;
using Content.Shared.Stealth;
using Content.Shared.Stealth.Components;
using Robust.Server.GameObjects;
using Robust.Server.GameStates;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class MidRoundTailOptimizationsTest
{
    private static void FillFloor(SharedMapSystem mapSys, TestMapData map, int radius)
    {
        for (var x = -radius; x <= radius; x++)
        {
            for (var y = -radius; y <= radius; y++)
            {
                mapSys.SetTile(map.Grid.Owner, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);
            }
        }
    }

    private static Dictionary<ICommonSession, HashSet<EntityUid>> GetTrackedOreSiloOverrides(OreSiloSystem system)
    {
        var field = typeof(OreSiloSystem).GetField("_sessionOverrides", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new InvalidOperationException("OreSiloSystem._sessionOverrides not found.");
        return (Dictionary<ICommonSession, HashSet<EntityUid>>) field.GetValue(system)!;
    }

    private static Dictionary<ICommonSession, HashSet<EntityUid>> GetPvsSessionOverrides(PvsOverrideSystem system)
    {
        var field = typeof(PvsOverrideSystem).GetField("SessionOverrides", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new InvalidOperationException("PvsOverrideSystem.SessionOverrides not found.");
        return (Dictionary<ICommonSession, HashSet<EntityUid>>) field.GetValue(system)!;
    }

    private static bool HasOverride(Dictionary<ICommonSession, HashSet<EntityUid>> overrides, ICommonSession session, EntityUid uid)
    {
        return overrides.TryGetValue(session, out var set) && set.Contains(uid);
    }

    [Test]
    public async Task NpcUtilityQueriesGateHostilesAndConsumables()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var mapSys = server.System<SharedMapSystem>();
        var util = server.System<NPCUtilitySystem>();

        await server.WaitAssertion(() =>
        {
            FillFloor(mapSys, map, 6);
            var grid = map.Grid.Owner;
            EntityCoordinates Local(float x, float y) => new(grid, x, y);

            // Hostile query: faction hostility, explicit hostiles, ignored exceptions, and stealth.
            var owner = em.SpawnAttachedTo("MobXeno", Local(0, 0));
            var hostile = em.SpawnAttachedTo("MobCarp", Local(2, 0));
            var friendly = em.SpawnAttachedTo("MobXeno", Local(0, 2));
            var ignored = em.SpawnAttachedTo("MobCarp", Local(-2, 0));
            var stealth = em.SpawnAttachedTo("MobCarp", Local(0, -2));
            var explicitHostile = em.SpawnAttachedTo("MobMouse", Local(2, 2));

            var factionSys = server.System<NpcFactionSystem>();
            factionSys.IgnoreEntity(owner, ignored);
            factionSys.AggroEntity(owner, explicitHostile);
            em.EnsureComponent<StealthComponent>(stealth);
            server.System<SharedStealthSystem>().SetEnabled(stealth, true);

            var hostileBoard = new NPCBlackboard();
            hostileBoard.SetValue(NPCBlackboard.Owner, owner);
            hostileBoard.SetValue("VisionRadius", 10f);
            hostileBoard.SetValue("AggroVisionRadius", 10f);

            var hostiles = util.GetEntities(hostileBoard, "NearbyMeleeTargets", bestOnly: false);
            Assert.That(hostiles.Entities.Keys, Is.EquivalentTo(new[] { hostile, explicitHostile }),
                "NearbyHostilesQuery must include hostile/explicit targets and exclude friendly, ignored, and stealthed entities.");
            var highestHostile = util.GetHighestEntity(hostileBoard, "NearbyMeleeTargets");
            Assert.That(new[] { hostile, explicitHostile }, Does.Contain(highestHostile));

            // Food/Drink considerations and closed-openable gating.
            var mouse = em.SpawnAttachedTo("MobMouse", Local(5, 5));
            var hunger = em.GetComponent<HungerComponent>(mouse);
            var thirst = em.GetComponent<ThirstComponent>(mouse);
            var hungerSys = server.System<HungerSystem>();
            hungerSys.SetHunger(mouse, 13f, hunger);
#pragma warning disable RA0002 // Fixture sets the thirst threshold without waiting for the hydration update tick.
            thirst.CurrentThirstThreshold = ThirstThreshold.Thirsty;
#pragma warning restore RA0002

            var bread = em.SpawnAttachedTo("FoodBreadPlainSlice", Local(5.4f, 5.05f));
            var closedTin = em.SpawnAttachedTo("FoodTinBeans", Local(4.6f, 5.05f));
            var cola = em.SpawnAttachedTo("DrinkColaCan", Local(5.05f, 5.4f));

            var board = new NPCBlackboard();
            board.SetValue(NPCBlackboard.Owner, mouse);
            board.SetValue("VisionRadius", 10f);
            board.SetValue("AggroVisionRadius", 10f);

            var food = util.GetEntities(board, "NearbyFood", bestOnly: false);
            Assert.That(food.Entities.ContainsKey(bread), Is.True);
            Assert.That(food.Entities.ContainsKey(closedTin), Is.False, "Closed food must be gated before CanConsume.");
            Assert.That(util.GetHighestEntity(board, "NearbyFood"), Is.EqualTo(bread));

            var drink = util.GetEntities(board, "NearbyDrink", bestOnly: false);
            Assert.That(drink.Entities.ContainsKey(cola), Is.False, "Closed drinks must be gated before CanConsume.");

            server.System<OpenableSystem>().SetOpen(cola, true);
            drink = util.GetEntities(board, "NearbyDrink", bestOnly: false);
            Assert.That(drink.Entities.ContainsKey(cola), Is.True);
            Assert.That(util.GetHighestEntity(board, "NearbyDrink"), Is.EqualTo(cola));

            // Hunger highs gate FoodValueCon; thirst highs gate DrinkValueCon.
            hungerSys.SetHunger(mouse, hunger.Thresholds[HungerThreshold.Overfed] + 100f, hunger);
            Assert.That(util.GetEntities(board, "NearbyFood", bestOnly: false).Entities, Is.Empty);
            hungerSys.SetHunger(mouse, 13f, hunger);
            Assert.That(util.GetEntities(board, "NearbyFood", bestOnly: false).Entities.ContainsKey(bread), Is.True);

#pragma warning disable RA0002 // Fixture drives the thirst threshold directly for both branches.
            thirst.CurrentThirstThreshold = ThirstThreshold.OverHydrated;
#pragma warning restore RA0002
            Assert.That(util.GetEntities(board, "NearbyDrink", bestOnly: false).Entities, Is.Empty);
#pragma warning disable RA0002 // Fixture restores the thirsty threshold for the positive branch.
            thirst.CurrentThirstThreshold = ThirstThreshold.Thirsty;
#pragma warning restore RA0002
            Assert.That(util.GetEntities(board, "NearbyDrink", bestOnly: false).Entities.ContainsKey(cola), Is.True);

            // Pirate: repeated lookups must still see the current contents of each item.
            var solutions = server.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(cola, "drink", out var soda), Is.True);
            solutions.RemoveAllSolution(soda!.Value);
            Assert.That(util.GetEntities(board, "NearbyDrink", bestOnly: false).Entities.ContainsKey(cola), Is.False);
            Assert.That(util.GetEntities(board, "NearbyFood", bestOnly: false).Entities.ContainsKey(bread), Is.True);

            _ = friendly;
            _ = ignored;
            _ = stealth;
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PausedActiveNpcDoesNotAdvancePlan()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;

        await server.WaitAssertion(() =>
        {
            var mapSys = server.System<SharedMapSystem>();
            FillFloor(mapSys, map, 2);
            var uid = em.SpawnAttachedTo("MobCockroach", mapSys.GridTileToLocal(map.Grid.Owner, map.Grid.Comp, Vector2i.Zero));
            var htn = em.GetComponent<HTNComponent>(uid);
            if (!em.HasComponent<ActiveNPCComponent>(uid))
                server.System<NPCSystem>().WakeNPC(uid, htn);

            htn.PlanAccumulator = 10f;
            var cursor = 0;
            var system = server.System<HTNSystem>();
            var metadata = server.System<MetaDataSystem>();
            metadata.SetEntityPaused(uid, true);
            system.UpdateNPC(ref cursor, int.MaxValue, 1f);
            Assert.That(htn.PlanAccumulator, Is.EqualTo(10f));
            metadata.SetEntityPaused(uid, false);
            system.UpdateNPC(ref cursor, int.MaxValue, 1f);
            Assert.That(htn.PlanAccumulator, Is.EqualTo(9f));
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SpreaderIdleIsAllocationFreeAndActiveBudgetSpreadsNeighbors()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var mapSys = server.System<SharedMapSystem>();
        var spreaderSys = server.System<SpreaderSystem>();
        var otherMap = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            FillFloor(mapSys, map, 3);
            var grid = map.Grid.Owner;
            if (!em.HasComponent<SpreaderGridComponent>(grid))
                em.EnsureComponent<SpreaderGridComponent>(grid);
            var gridComp = em.GetComponent<SpreaderGridComponent>(grid);

            Assert.That(em.Count<ActiveEdgeSpreaderComponent>(), Is.Zero);

            for (var i = 0; i < 8; i++)
                spreaderSys.Update(SpreaderSystem.SpreadCooldownSeconds);

            var allocBefore = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 20; i++)
                spreaderSys.Update(SpreaderSystem.SpreadCooldownSeconds);
            var allocAfter = GC.GetAllocatedBytesForCurrentThread();

            Assert.That(allocAfter - allocBefore, Is.Zero, "Idle SpreaderSystem ticks should not allocate budget arrays/lists.");
            Assert.That(em.Count<ActiveEdgeSpreaderComponent>(), Is.Zero);
            Assert.That(gridComp.UpdateAccumulator, Is.GreaterThanOrEqualTo(0f));
            Assert.That(em.Count<KudzuComponent>(), Is.Zero);

            var kudzu = em.SpawnAttachedTo("Kudzu", mapSys.GridTileToLocal(grid, map.Grid.Comp, Vector2i.Zero));
            var kudzuComp = em.GetComponent<KudzuComponent>(kudzu);
            kudzuComp.GrowthLevel = 3;
            kudzuComp.SpreadChance = 1f;
            kudzuComp.TimeAccumulated = 0f;

            var xform = em.GetComponent<TransformComponent>(kudzu);
            if (!xform.Anchored)
                server.System<SharedTransformSystem>().AnchorEntity(kudzu, xform);

            var before = em.Count<KudzuComponent>();
            gridComp.UpdateAccumulator = 0.05f;
            var otherGrid = em.EnsureComponent<SpreaderGridComponent>(otherMap.Grid.Owner);
            otherGrid.UpdateAccumulator = 0.15f;
            spreaderSys.Update(0.1f);
            Assert.That(kudzuComp.TimeAccumulated, Is.EqualTo(SpreaderSystem.SpreadCooldownSeconds));
            spreaderSys.Update(0.1f);
            Assert.That(kudzuComp.TimeAccumulated, Is.EqualTo(SpreaderSystem.SpreadCooldownSeconds),
                "A different grid became due while the original grid still had spare budget.");

            // Three more updates on the original grid reach the 1s growth threshold.
            for (var i = 0; i < 3; i++)
                spreaderSys.Update(SpreaderSystem.SpreadCooldownSeconds);

            Assert.That(em.Count<KudzuComponent>(), Is.EqualTo(before + 1),
                "The grid budget should permit one spread update and spawn exactly one neighbor.");

            var other = EntityUid.Invalid;
            var query = em.EntityQueryEnumerator<KudzuComponent>();
            while (query.MoveNext(out var uid, out _))
            {
                if (uid != kudzu)
                    other = uid;
            }

            Assert.That(other, Is.Not.EqualTo(EntityUid.Invalid));
            var originPos = em.GetComponent<TransformComponent>(kudzu).LocalPosition;
            var spawnedPos = em.GetComponent<TransformComponent>(other).LocalPosition;
            Assert.That(Vector2.Distance(originPos, spawnedPos), Is.EqualTo(1f).Within(0.01f),
                "Kudzu should spread to an adjacent tile.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PollenEmitterEmitsMergesRefreshesAndExpiresMarkers()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var timing = server.ResolveDependency<IGameTiming>();

        EntityUid emitter = default;
        EntityUid marker = default;
        TimeSpan firstExpiry = default;

        int TicksFor(float seconds) =>
            (int) Math.Ceiling(seconds / timing.TickPeriod.TotalSeconds) + 1;

        await server.WaitPost(() =>
        {
            emitter = em.SpawnAttachedTo(null, map.GridCoords);
            var comp = em.AddComponent<EmitPollenComponent>(emitter);
            comp.PollenId = "FoodApple";
            comp.EmitInterval = 0.15f;
            comp.MinEmitInterval = 0.15f;
            comp.EmitIntervalVariance = 0f;
            comp.PollenLifetime = 0.6f;
            comp.MergeRadius = 10f;
            // Startup queued at TimeSpan.Zero; live timestamp is due immediately and is re-checked on pop.
            comp.NextEmitTime = timing.CurTime;
        });

        await server.WaitRunTicks(TicksFor(0.08f));
        await server.WaitAssertion(() =>
        {
            var comp = em.GetComponent<EmitPollenComponent>(emitter);
            Assert.That(comp.LastMarkerEntity, Is.Not.Null, "Emitter should have spawned a pollen marker.");
            marker = comp.LastMarkerEntity!.Value;
            Assert.That(em.HasComponent<PollenMarkerComponent>(marker), Is.True);
            firstExpiry = em.GetComponent<PollenMarkerComponent>(marker).ExpiresAt;
        });

        await server.WaitRunTicks(TicksFor(0.2f));
        await server.WaitAssertion(() =>
        {
            var comp = em.GetComponent<EmitPollenComponent>(emitter);
            Assert.That(comp.LastMarkerEntity, Is.EqualTo(marker), "A nearby emission should merge into the previous marker.");
            Assert.That(em.HasComponent<PollenMarkerComponent>(marker), Is.True);
            var refreshed = em.GetComponent<PollenMarkerComponent>(marker).ExpiresAt;
            Assert.That(refreshed, Is.GreaterThan(firstExpiry), "Merging should refresh ExpiresAt.");
            // Push the next emission far into the future; stale queue entries must re-check the live timestamp.
            comp.NextEmitTime = timing.CurTime + TimeSpan.FromSeconds(30);
        });

        await server.WaitRunTicks(TicksFor(1.0f));
        await server.WaitAssertion(() =>
        {
            Assert.That(em.Deleted(marker), Is.True, "Expired pollen markers must be queue-deleted.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OreSiloTracksSessionOverridesOnEnterSteadyAndLeave()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var session = pair.Player!;
        var oreSilo = server.System<OreSiloSystem>();
        var pvs = server.System<PvsOverrideSystem>();

        EntityUid silo = default;
        EntityUid actor = default;

        await server.WaitAssertion(() =>
        {
            silo = em.SpawnAttachedTo(null, map.GridCoords);
            em.AddComponent<OreSiloComponent>(silo);
            var client = em.SpawnAttachedTo(null, map.GridCoords);
#pragma warning disable RA0002 // Fixture links the client directly to the test silo without material transfer.
            em.AddComponent<OreSiloClientComponent>(client).Silo = silo;
#pragma warning restore RA0002

            actor = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            Assert.That(server.PlayerMan.SetAttachedEntity(session, actor), Is.True);
        });

        await server.WaitAssertion(() =>
        {
            oreSilo.Update(0.05f);
            var tracked = GetTrackedOreSiloOverrides(oreSilo);
            var pvsOverrides = GetPvsSessionOverrides(pvs);
            Assert.That(HasOverride(tracked, session, silo), Is.True);
            Assert.That(HasOverride(pvsOverrides, session, silo), Is.True);

            var trackedSet = tracked[session];
            oreSilo.Update(0.05f);
            Assert.That(ReferenceEquals(tracked[session], trackedSet), Is.True, "Steady ticks should reuse the tracked set.");
            Assert.That(tracked[session], Has.Count.EqualTo(1));
            Assert.That(HasOverride(pvsOverrides, session, silo), Is.True);

            server.System<SharedTransformSystem>().SetCoordinates(actor, map.GridCoords.Offset(new Vector2(50f, 0f)));
            oreSilo.Update(0.05f);

            Assert.That(HasOverride(tracked, session, silo), Is.False, "Leaving range should remove the tracked override.");
            Assert.That(HasOverride(pvsOverrides, session, silo), Is.False, "Leaving range should remove the PVS override.");
            Assert.That(server.PlayerMan.SetAttachedEntity(session, null), Is.True);
            oreSilo.Update(0.05f);
            Assert.That(tracked.ContainsKey(session), Is.False, "Sessions absent from the actor query should be cleaned up.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task IgnitionSourceExposesHotspotOnlyWhenIgnited()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;

        await server.WaitAssertion(() =>
        {
            var atmos = server.System<AtmosphereSystem>();
            var ignition = server.System<IgnitionSourceSystem>();
            var grid = map.Grid.Owner;
            var gridAtmos = em.EnsureComponent<GridAtmosphereComponent>(grid);
            var overlay = em.EnsureComponent<GasTileOverlayComponent>(grid);
            var xform = em.GetComponent<TransformComponent>(grid);

            var processEnt = new Entity<GridAtmosphereComponent, GasTileOverlayComponent, MapGridComponent, TransformComponent>(
                grid, gridAtmos, overlay, map.Grid.Comp, xform);
#pragma warning disable CS8632 // Project nullable annotations are disabled; atmos API requires the annotated tuple.
            var mapEnt = new Entity<MapAtmosphereComponent?>(map.MapUid, null);
#pragma warning restore CS8632
            // Revalidate the grid once so the tile atmosphere entry exists and owns real air.
            atmos.RunProcessingFull(processEnt, mapEnt, atmos.AtmosTime);

            var mix = atmos.GetTileMixture((grid, gridAtmos), mapEnt, Vector2i.Zero, excite: true);
            Assert.That(mix, Is.Not.Null);
            Assert.That(mix!.Immutable, Is.False);
            mix.SetMoles(Gas.Oxygen, 10f);
            mix.SetMoles(Gas.Plasma, 5f);
            mix.Temperature = 300f;

            var sourceUid = em.SpawnAttachedTo(null, map.GridCoords);
            var source = em.AddComponent<IgnitionSourceComponent>(sourceUid);
            ignition.SetIgnited((sourceUid, source), false);
            ignition.Update(0f);
            Assert.That(atmos.IsHotspotActive(grid, Vector2i.Zero), Is.False,
                "Unlit ignition sources must not expose a hotspot.");

            ignition.SetIgnited((sourceUid, source), true);
            ignition.Update(0f);
            Assert.That(atmos.IsHotspotActive(grid, Vector2i.Zero), Is.True,
                "Ignited ignition sources must expose a hotspot.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task EmbeddedSyringeInjectsUpToCapAndResetsWhenDetached()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;

        await server.WaitAssertion(() =>
        {
            var grid = map.Grid.Owner;
            var target = em.SpawnAttachedTo("MobHuman", new EntityCoordinates(grid, 0f, 0f));
            var syringe = em.SpawnAttachedTo("Syringe", new EntityCoordinates(grid, 0.5f, 0f));

            var inject = em.GetComponent<SolutionInjectWhileEmbeddedComponent>(syringe);
            var projectile = em.GetComponent<EmbeddableProjectileComponent>(syringe);
            var physics = em.GetComponent<PhysicsComponent>(syringe);
            server.System<SharedPhysicsSystem>().SetBodyStatus(syringe, physics, BodyStatus.OnGround);

            inject.MaxInjections = 2;
            inject.Injections = 0;
            inject.TransferAmount = FixedPoint2.New(1);
            inject.UpdateInterval = TimeSpan.FromSeconds(0.5);
            var now = server.Timing.CurTime;
            inject.NextUpdate = now - TimeSpan.FromSeconds(10);

            var solutions = server.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(syringe, inject.Solution, out var syringeSolution, out _), Is.True);
            Assert.That(solutions.TryAddReagent(syringeSolution!.Value, "Water", FixedPoint2.New(10)), Is.True);

            projectile.EmbeddedIntoUid = target;

            var system = server.System<SolutionInjectWhileEmbeddedSystem>();
            for (var i = 0; i < 5; i++)
                system.Update(0.05f);

            Assert.That(inject.Injections, Is.EqualTo(2), "Embedded injections must stop at MaxInjections.");
            Assert.That(syringeSolution.Value.Comp.Solution.Volume, Is.EqualTo(FixedPoint2.New(8)),
                "Exactly two units should have been transferred.");

            projectile.EmbeddedIntoUid = null;
            system.Update(0.05f);
            Assert.That(inject.Injections, Is.Zero, "Detached grounded injectors must reset Injections to zero.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BiomeArrivalLoadsVisibleChunksForAllViewsBeforeDistantTerrain()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(CVars.NetPVS, true);
            server.CfgMan.SetCVar(CVars.NetMaxUpdateRange, 25f);
            server.CfgMan.SetCVar(CVars.NetPvsPriorityRange, 32.5f);
            var em = server.EntMan;
            em.AddComponent<MapGridComponent>(map.MapUid);
            em.DeleteEntity(map.Grid.Owner);
            var biome = em.AddComponent<BiomeComponent>(map.MapUid);
            var system = server.System<BiomeSystem>();
            var views = server.System<ViewSubscriberSystem>();
            var session = pair.Player!;
            var body = em.SpawnAttachedTo(null, new EntityCoordinates(map.MapUid, -4f, 4f));
            var camera = em.SpawnAttachedTo(null, new EntityCoordinates(map.MapUid, 92f, 4f));
            server.PlayerMan.SetAttachedEntity(session, body);
            views.AddViewSubscriber(camera, session);

            // Each view requests 9x9 chunks, but only 6x6 intersect priority PVS chunks.
            // The negative coordinates also exercise flooring at the map origin.
            system.Update(0.05f);
            foreach (var offset in new[] { 0, 96 })
            for (var x = -32; x <= 8; x += 8)
            for (var y = -16; y <= 24; y += 8)
                Assert.That(biome.LoadedChunks, Does.Contain(new Vector2i(x + offset, y)));

            Assert.That(biome.LoadedChunks.Count, Is.InRange(72, 81));
            views.RemoveViewSubscriber(camera, session);
            for (var i = 0; i < 5; i++)
                system.Update(0.05f);

            Assert.That(biome.LoadedChunks, Has.Count.EqualTo(81));
            Assert.That(biome.LoadedChunks, Does.Contain(new Vector2i(-40, -32)));
            Assert.That(biome.LoadedChunks, Does.Not.Contain(new Vector2i(88, 0)));

            // With culling off, the entire newly requested area must load immediately.
            server.CfgMan.SetCVar(CVars.NetPVS, false);
            views.AddViewSubscriber(camera, session);
            system.Update(0.05f);
            Assert.That(biome.LoadedChunks, Has.Count.EqualTo(162));
            views.RemoveViewSubscriber(camera, session);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BiomeSystemUpdateWithoutBiomesIsSafeNoOp()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        await pair.CreateTestMap();
        var em = server.EntMan;
        var biome = server.System<BiomeSystem>();

        await server.WaitAssertion(() =>
        {
            var before = em.Count<BiomeComponent>();
            for (var i = 0; i < 10; i++)
                biome.Update(0.05f);
            Assert.That(em.Count<BiomeComponent>(), Is.EqualTo(before));
        });

        await pair.CleanReturnAsync();
    }
}
