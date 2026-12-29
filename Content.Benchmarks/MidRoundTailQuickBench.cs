// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using Content.Goobstation.Shared.Nullspace;
using Content.IntegrationTests;
using Content.Server.Atmos.Components;
using Content.Server.Botany.Components;
using Content.Server.Chemistry.Components;
using Content.Server.Chemistry.EntitySystems;
using Content.Server.IgnitionSource;
using Content.Server.Materials;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Server._Pirate.StarlightSpecies.Pollen;
using Content.Server.Spreader;
using Content.Shared._Pirate.StarlightSpecies.Pollen.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Content.Shared.IgnitionSource;
using Content.Shared.Maps;
using Content.Shared.Materials.OreSilo;
using Content.Shared.NPC;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Parallax.Biomes;
using Content.Shared.Projectiles;
using Content.Shared.Warps;
using Robust.Shared;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Content.Benchmarks;

/// <summary>
/// Phase 0 deterministic headless profiler for the mid-round server-only tail:
/// NPCUtilitySystem, SpreaderSystem, PollenEmitterSystem, OreSiloSystem,
/// IgnitionSourceSystem and SolutionInjectWhileEmbeddedSystem.
/// Leaves Content.Server untouched so the baseline reflects current production code.
/// </summary>
public static class MidRoundTailQuickBench
{
    private const int DefaultWarmupTicks = 40;
    private const int DefaultMeasureTicks = 120;
    private const float DefaultDt = 0.05f;
    private const int DefaultSeed = 42;
    private const int NpcQueriesPerTick = 60;
    private const int SpreaderActiveTarget = 50;
    private const int PollenEmitterTarget = 250;
    private const int PollenMarkerTarget = 150;
    private const int OreSiloClientTarget = 30;
    private const int OreSiloExtraActors = 64;
    private const int IgnitionUnlitToSpawn = 600;
    private const int IgnitionLitToSpawn = 5;
    private const int InjectUnembeddedTarget = 300;
    private const int InjectEmbeddedTarget = 4;

    private sealed class RowResult
    {
        public readonly string Name;
        public readonly double[] Samples;
        public readonly long TotalAlloc;
        public readonly double TotalCpuMs;
        public readonly int Count;

        public RowResult(string name, double[] samples, long totalAlloc, double totalCpuMs = 0)
        {
            Name = name;
            Samples = samples;
            TotalAlloc = totalAlloc;
            TotalCpuMs = totalCpuMs;
            Count = samples.Length;
        }

        public double MeanUs => Count > 0 ? Samples.Average() : 0.0;
        public double AllocPerTick => Count > 0 ? (double) TotalAlloc / Count : 0.0;
        public double CpuMsPerTick => Count > 0 ? TotalCpuMs / Count : 0.0;
    }

    private static string ResolveMapPath(string mapArg) => mapArg switch
    {
        "box" => "Maps/_Goobstation/box.yml",
        "saltern" => "Maps/_Pirate/saltern.yml",
        "delta" => "Maps/_Goobstation/delta.yml",
        "fland" => "Maps/_Goobstation/fland.yml",
        _ => mapArg,
    };

    private static int GetEnvInt(string name, int fallback)
    {
        var raw = Environment.GetEnvironmentVariable(name);
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var val) && val > 0
            ? val
            : fallback;
    }

    private static double TicksToUs(long ticks) => ticks * 1_000_000.0 / Stopwatch.Frequency;

    private static double Percentile(double[] sorted, double p)
    {
        if (sorted.Length == 0)
            return 0.0;

        var idx = (int) Math.Ceiling(p * sorted.Length) - 1;
        idx = Math.Clamp(idx, 0, sorted.Length - 1);
        return sorted[idx];
    }

    private static void PrintStatsHeader()
    {
        Console.WriteLine($"{"System",-44} | {"mean us",9} | {"p50 us",9} | {"p95 us",9} | {"p99 us",9} | {"max us",9} | {"alloc B/t",10} | {"cpu ms/t",8}");
        Console.WriteLine(new string('-', 133));
    }

    private static void PrintRow(string name, double[] samples, long totalAlloc, int count, double totalCpuMs = 0)
    {
        if (count <= 0)
        {
            Console.WriteLine($"{name,-44} | {"n/a",9} | {"n/a",9} | {"n/a",9} | {"n/a",9} | {"n/a",9} | {"n/a",10} | {"n/a",8}");
            return;
        }

        var sorted = (double[]) samples.Clone();
        Array.Sort(sorted);
        var mean = sorted.Average();
        Console.WriteLine($"{name,-44} | {mean,9:F1} | {Percentile(sorted, 0.50),9:F1} | {Percentile(sorted, 0.95),9:F1} | {Percentile(sorted, 0.99),9:F1} | {sorted[^1],9:F1} | {(double) totalAlloc / count,10:F0} | {totalCpuMs / count,8:F3}");
    }

    private static void PrintRow(string name, RowResult result) =>
        PrintRow(name, result.Samples, result.TotalAlloc, result.Count, result.TotalCpuMs);

    private static RowResult MeasureSystem(
        string name,
        int warmupTicks,
        int measureTicks,
        float dt,
        IGameTiming timing,
        Action<float> step,
        Action? afterTick = null)
    {
        for (var w = 0; w < warmupTicks; w++)
        {
            timing.CurTick = new GameTick(timing.CurTick.Value + 1);
            step(dt);
            afterTick?.Invoke();
        }

        var proc = Process.GetCurrentProcess();
        var samples = new double[measureTicks];
        long totalAlloc = 0;
        double totalCpuMs = 0;
        for (var t = 0; t < measureTicks; t++)
        {
            timing.CurTick = new GameTick(timing.CurTick.Value + 1);
            var b0 = GC.GetAllocatedBytesForCurrentThread();
            var cpu0 = proc.TotalProcessorTime;
            var t0 = Stopwatch.GetTimestamp();
            step(dt);
            var us = TicksToUs(Stopwatch.GetTimestamp() - t0);
            var cpu1 = proc.TotalProcessorTime;
            var b1 = GC.GetAllocatedBytesForCurrentThread();
            afterTick?.Invoke();
            samples[t] = us;
            totalAlloc += Math.Max(0, b1 - b0);
            totalCpuMs += (cpu1 - cpu0).TotalMilliseconds;
        }

        return new RowResult(name, samples, totalAlloc, totalCpuMs);
    }

    private static EntityCoordinates Offset(EntityCoordinates coords, float x, float y) =>
        coords.Offset(new Vector2(x, y));

    private static HashSet<EntityUid> CollectPollenMarkers(IEntityManager entMan)
    {
        var result = new HashSet<EntityUid>();
        var query = entMan.EntityQueryEnumerator<PollenMarkerComponent>();
        while (query.MoveNext(out var uid, out _))
            result.Add(uid);
        return result;
    }

    private static List<Vector2i> CollectFreeFloorTiles(
        IEntityManager entMan,
        SharedMapSystem mapSys,
        TurfSystem turfSys,
        EntityUid mainGrid,
        MapGridComponent gridComp,
        int maxCandidates)
    {
        var tiles = new List<Vector2i>();
        foreach (var tile in mapSys.GetAllTiles(mainGrid, gridComp))
        {
            if (tile.Tile.IsEmpty || turfSys.IsSpace(tile))
                continue;

            if (mapSys.GetAnchoredEntities(mainGrid, gridComp, tile.GridIndices).MoveNext(out _))
                continue;

            tiles.Add(tile.GridIndices);
            if (tiles.Count >= maxCandidates)
                break;
        }

        tiles.Sort((a, b) =>
        {
            var cmp = a.X.CompareTo(b.X);
            return cmp != 0 ? cmp : a.Y.CompareTo(b.Y);
        });
        return tiles;
    }

    public static async Task RunAsync(string mapArg)
    {
#if !DEBUG
        ProgramShared.PathOffset = "";
#endif
        var mapPath = ResolveMapPath(mapArg);
        var warmupTicks = GetEnvInt("TAIL_WARMUP", DefaultWarmupTicks);
        var measureTicks = GetEnvInt("TAIL_ITERS", DefaultMeasureTicks);
        var dt = DefaultDt;

        PoolManager.Startup();
        try
        {
            var logOut = Environment.GetEnvironmentVariable("TAIL_DEBUG") != null ? Console.Out : StreamWriter.Null;
            var pair = await PoolManager.GetServerClient(
                new PoolSettings { Connected = true, Dirty = true },
                testContext: new ExternalTestContext($"MidRoundTailQuickBench_{mapArg}", logOut));
            try
            {
                var entMan = pair.Server.ResolveDependency<IEntityManager>();
                var timing = pair.Server.ResolveDependency<IGameTiming>();
                var playerMan = pair.Server.ResolveDependency<ISharedPlayerManager>();
                pair.Server.CfgMan.SetCVar(CVars.NetPVS, true);
                pair.Server.CfgMan.SetCVar(CVars.NetTickrate, 20);
                pair.Server.CfgMan.SetCVar(CVars.ThreadParallelCount, 0);
                pair.Server.ResolveDependency<IRobustRandom>().SetSeed(DefaultSeed);

                EntityUid mainGrid = default;
                EntityCoordinates[] spawns = Array.Empty<EntityCoordinates>();

                await pair.Server.WaitPost(() =>
                {
                    var path = new ResPath(mapPath);
                    var opts = DeserializationOptions.Default with { InitializeMaps = true };
                    if (!entMan.System<MapLoaderSystem>().TryLoadMap(path, out _, out _, opts))
                        throw new Exception($"Map load failed: {mapPath}");

                    var bestTiles = -1;
                    var gridQuery = entMan.EntityQueryEnumerator<GridAtmosphereComponent, MapGridComponent>();
                    while (gridQuery.MoveNext(out var uid, out var ga, out _))
                    {
                        if (ga.Tiles.Count > bestTiles)
                        {
                            bestTiles = ga.Tiles.Count;
                            mainGrid = uid;
                        }
                    }

                    if (mainGrid == default)
                        throw new Exception($"No main grid found in {mapPath}");

                    spawns = entMan.AllComponentsList<WarpPointComponent>()
                        .Where(x => entMan.GetComponent<TransformComponent>(x.Uid).GridUid == mainGrid)
                        .OrderBy(x => x.Component.Location)
                        .Select(x => entMan.GetComponent<TransformComponent>(x.Uid).Coordinates)
                        .ToArray();

                    if (spawns.Length == 0)
                        spawns = new[] { new EntityCoordinates(mainGrid, Vector2.Zero) };
                });

                await pair.Server.WaitRunTicks(5);

                var sessions = await pair.Server.AddDummySessions(OreSiloExtraActors);

                await pair.Server.WaitPost(() =>
                {
                    var mapSys = entMan.System<SharedMapSystem>();
                    var transformSys = entMan.System<SharedTransformSystem>();
                    var turfSys = entMan.System<TurfSystem>();
                    var solSys = entMan.System<SharedSolutionContainerSystem>();
                    var npcUtility = entMan.System<NPCUtilitySystem>();
                    var hungerSys = entMan.System<HungerSystem>();
                    var spreaderSys = entMan.System<SpreaderSystem>();
                    var pollenSys = entMan.System<PollenEmitterSystem>();
                    var oreSiloSys = entMan.System<OreSiloSystem>();
                    var ignitionSys = entMan.System<IgnitionSourceSystem>();
                    var injectSys = entMan.System<SolutionInjectWhileEmbeddedSystem>();

                    var mainGridComp = entMan.GetComponent<MapGridComponent>(mainGrid);
                    if (!entMan.HasComponent<SpreaderGridComponent>(mainGrid))
                        entMan.EnsureComponent<SpreaderGridComponent>(mainGrid);

                    var rows = new List<RowResult>();

                    // ------------------------------------------------------------
                    // 1. NPCUtilitySystem — deterministic 60-query batch per tick
                    // ------------------------------------------------------------
                    const int mouseOwners = 20;
                    const int xenoOwners = 12;
                    var mice = new List<NPCBlackboard>(mouseOwners);
                    var xenos = new List<NPCBlackboard>(xenoOwners);
                    var npcOwnerCount = 0;
                    var npcFoodCount = 0;
                    var npcDrinkCount = 0;
                    var npcWeaponCount = 0;
                    var npcHostileCount = 0;

                    for (var i = 0; i < mouseOwners; i++)
                    {
                        var baseCoord = spawns[i % spawns.Length];
                        var mouse = entMan.SpawnAttachedTo("MobMouse", baseCoord);
                        if (!entMan.TryGetComponent<HTNComponent>(mouse, out var htn))
                            throw new Exception($"Spawned MobMouse {mouse} has no HTNComponent");

                        // Place hunger in the Peckish band (below Okay) so FoodValueCon
                        // actually exercises TotalFoodUtilityConditioned. Mouse thirst
                        // starts in the Okay band, which also passes the DrinkValueCon gate.
                        if (entMan.TryGetComponent<HungerComponent>(mouse, out var hunger))
                            hungerSys.SetHunger(mouse, 13f, hunger);

                        entMan.SpawnAttachedTo("FoodBreadPlainSlice", Offset(baseCoord, 0.4f, 0.05f));
                        entMan.SpawnAttachedTo("FoodBreadPlainSlice", Offset(baseCoord, -0.4f, -0.05f));
                        npcFoodCount += 2;
                        entMan.SpawnAttachedTo("DrinkColaCan", Offset(baseCoord, 0.05f, 0.4f));
                        entMan.SpawnAttachedTo("DrinkWaterBottleFull", Offset(baseCoord, -0.05f, -0.4f));
                        npcDrinkCount += 2;

                        entMan.SpawnAttachedTo("WeaponLaserCarbine", Offset(baseCoord, 1.6f, 0.2f));
                        entMan.SpawnAttachedTo("WeaponPistolMk58", Offset(baseCoord, -1.6f, -0.2f));
                        entMan.SpawnAttachedTo("CombatKnife", Offset(baseCoord, 1.6f, 1.0f));
                        entMan.SpawnAttachedTo("MagazinePistol", Offset(baseCoord, -1.6f, 1.0f));
                        npcWeaponCount += 4;

                        mice.Add(htn.Blackboard);
                        npcOwnerCount++;
                    }

                    for (var i = 0; i < xenoOwners; i++)
                    {
                        var baseCoord = spawns[(i + mouseOwners) % spawns.Length];
                        var xeno = entMan.SpawnAttachedTo("MobXeno", baseCoord);
                        if (!entMan.TryGetComponent<HTNComponent>(xeno, out var htn))
                            throw new Exception($"Spawned MobXeno {xeno} has no HTNComponent");

                        // Rival Dragon-faction carp (Xeno is hostile to Dragon) and one NanoTrasen civilian.
                        var hostileA = entMan.SpawnAttachedTo("MobCarp", Offset(baseCoord, 1.8f, 0.0f));
                        var hostileB = entMan.SpawnAttachedTo("MobCarp", Offset(baseCoord, -1.8f, 0.0f));
                        entMan.SpawnAttachedTo("MobCarp", Offset(baseCoord, 0.0f, 1.8f));
                        entMan.SpawnAttachedTo("MobCivilian", Offset(baseCoord, 0.0f, -1.8f));
                        npcHostileCount += 4;

                        // Ensure TargetInLOSOrCurrentCon has an in-range current target.
                        htn.Blackboard.SetValue("Target", hostileA);
                        if (i == 6)
                            htn.Blackboard.SetValue(NPCBlackboard.CurrentOrderedTarget, hostileB);

                        // Exercise real TargetInLOSCon (NullspaceVisibleQuarry ComponentQuery) too.
                        var quarry = entMan.SpawnAttachedTo(null, Offset(baseCoord, 1.2f, 1.2f));
                        entMan.AddComponent<NullspacePlayerComponent>(quarry);

                        xenos.Add(htn.Blackboard);
                        npcOwnerCount++;
                    }

                    var npcBoards = new NPCBlackboard[NpcQueriesPerTick];
                    var npcProtos = new string[NpcQueriesPerTick];
                    var callCount = 0;

                    void AddCall(NPCBlackboard board, string proto)
                    {
                        if (callCount >= NpcQueriesPerTick)
                            throw new Exception("Too many NPC utility query calls");

                        npcBoards[callCount] = board;
                        npcProtos[callCount] = proto;
                        callCount++;
                    }

                    for (var i = 0; i < 12; i++)
                    {
                        AddCall(mice[i], "NearbyFood");
                        AddCall(mice[i], "NearbyDrink");
                    }
                    for (var i = 12; i < 20; i++)
                        AddCall(mice[i], "NearbyMeleeWeapons");
                    for (var i = 8; i < 12; i++)
                        AddCall(mice[i], "NearbyOnFire");
                    for (var i = 0; i < xenoOwners; i++)
                        AddCall(xenos[i], "NearbyMeleeTargets");
                    for (var i = 0; i < 4; i++)
                        AddCall(xenos[i], "NearbyGunTargets");
                    AddCall(xenos[4], "NearbyColdMeleeTargets");
                    AddCall(xenos[5], "NearbyColdMeleeTargets");
                    AddCall(xenos[6], "OrderedTargets");
                    AddCall(xenos[7], "NearbyPuddles");
                    AddCall(xenos[8], "NearbyGuns");
                    AddCall(mice[0], "NearbyAmmo");
                    AddCall(mice[1], "InventoryGuns");
                    AddCall(xenos[9], "NullspaceVisibleQuarry");

                    if (callCount != NpcQueriesPerTick)
                        throw new Exception($"NPC query batch has {callCount} calls, expected {NpcQueriesPerTick}");

                    var npcSamples = new double[measureTicks];
                    var npcBatch = new UtilityResult[NpcQueriesPerTick];
                    long npcAlloc = 0;
                    double npcCpuMs = 0;
                    var proc = Process.GetCurrentProcess();

                    for (var w = 0; w < warmupTicks; w++)
                    {
                        timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                        for (var q = 0; q < NpcQueriesPerTick; q++)
                            _ = npcUtility.GetEntities(npcBoards[q], npcProtos[q], bestOnly: true);
                    }

                    long npcQueryCalls = 0;
                    long npcNonEmpty = 0;
                    long npcEntityHits = 0;
                    long npcWinnerSum = 0;
                    var npcWinnerXorFirstTick = 0;

                    for (var t = 0; t < measureTicks; t++)
                    {
                        timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                        var b0 = GC.GetAllocatedBytesForCurrentThread();
                        var cpu0 = proc.TotalProcessorTime;
                        var t0 = Stopwatch.GetTimestamp();
                        for (var q = 0; q < NpcQueriesPerTick; q++)
                            npcBatch[q] = npcUtility.GetEntities(npcBoards[q], npcProtos[q], bestOnly: true);
                        var us = TicksToUs(Stopwatch.GetTimestamp() - t0);
                        var cpu1 = proc.TotalProcessorTime;
                        var b1 = GC.GetAllocatedBytesForCurrentThread();

                        npcSamples[t] = us;
                        npcAlloc += Math.Max(0, b1 - b0);
                        npcCpuMs += (cpu1 - cpu0).TotalMilliseconds;
                        npcQueryCalls += NpcQueriesPerTick;

                        var tickXor = 0;
                        for (var q = 0; q < NpcQueriesPerTick; q++)
                        {
                            var result = npcBatch[q];
                            var count = result.Entities.Count;
                            npcEntityHits += count;
                            if (count <= 0)
                                continue;

                            npcNonEmpty++;
                            var winner = result.GetHighest();
                            if (winner.IsValid())
                            {
                                npcWinnerSum += winner.Id;
                                tickXor ^= winner.Id;
                            }
                        }

                        if (t == 0)
                            npcWinnerXorFirstTick = tickXor;
                    }

                    var npcRow = new RowResult("NPCUtilitySystem (60q/t)", npcSamples, npcAlloc, npcCpuMs);
                    rows.Add(npcRow);

                    // ------------------------------------------------------------
                    // 2. SpreaderSystem — Idle then Active Burst
                    // ------------------------------------------------------------
                    var spreaderGrids = entMan.Count<SpreaderGridComponent>();
                    var nativeActiveSpreaders = 0;
                    var activeToClear = new List<EntityUid>();
                    var activeQuery = entMan.EntityQueryEnumerator<ActiveEdgeSpreaderComponent>();
                    while (activeQuery.MoveNext(out var uid, out _))
                    {
                        nativeActiveSpreaders++;
                        activeToClear.Add(uid);
                    }
                    foreach (var uid in activeToClear)
                        entMan.RemoveComponent<ActiveEdgeSpreaderComponent>(uid);

                    var idleSpreaderRow = MeasureSystem(
                        "SpreaderSystem (Idle 0 active)",
                        warmupTicks,
                        measureTicks,
                        dt,
                        timing,
                        spreaderSys.Update);
                    rows.Add(idleSpreaderRow);
                    var idleActiveObserved = entMan.Count<ActiveEdgeSpreaderComponent>();

                    var freeTiles = CollectFreeFloorTiles(entMan, mapSys, turfSys, mainGrid, mainGridComp, 20000);
                    if (freeTiles.Count < SpreaderActiveTarget)
                        throw new Exception($"Only found {freeTiles.Count} free floor tiles for spreaders");

                    var kudzuSpawned = 0;
                    var metalFoamSpawned = 0;
                    for (var i = 0; i < SpreaderActiveTarget; i++)
                    {
                        var tile = freeTiles[(int) ((long) i * freeTiles.Count / SpreaderActiveTarget)];
                        var proto = i % 2 == 0 ? "Kudzu" : "MetalFoam";
                        var uid = entMan.SpawnAttachedTo(proto, mapSys.GridTileToLocal(mainGrid, mainGridComp, tile));
                        if (!entMan.HasComponent<ActiveEdgeSpreaderComponent>(uid) ||
                            !entMan.HasComponent<EdgeSpreaderComponent>(uid))
                        {
                            throw new Exception($"Spreader prototype {proto} missing ActiveEdgeSpreader/EdgeSpreader");
                        }

                        if (!entMan.TryGetComponent<TransformComponent>(uid, out var xform) ||
                            xform.GridUid != mainGrid ||
                            !xform.Anchored)
                        {
                            if (xform == null || !transformSys.AnchorEntity(uid, xform))
                                throw new Exception($"Could not anchor spreader {proto} on tile {tile}");
                        }

                        if (proto == "Kudzu")
                            kudzuSpawned++;
                        else
                            metalFoamSpawned++;
                    }

                    var activeSpreadersBefore = entMan.Count<ActiveEdgeSpreaderComponent>();
                    var activeSpreaderRow = MeasureSystem(
                        $"SpreaderSystem (Active {SpreaderActiveTarget})",
                        warmupTicks,
                        measureTicks,
                        dt,
                        timing,
                        spreaderSys.Update);
                    rows.Add(activeSpreaderRow);
                    var activeSpreadersAfter = entMan.Count<ActiveEdgeSpreaderComponent>();

                    // ------------------------------------------------------------
                    // 3. PollenEmitterSystem — ~250 emitters + ~150 markers
                    // ------------------------------------------------------------
                    var nativePollenEmitters = entMan.Count<EmitPollenComponent>();
                    var nativePollenMarkers = entMan.Count<PollenMarkerComponent>();
                    var pollenNow = timing.CurTime;
                    var measurementStart = TimeSpan.FromSeconds(warmupTicks * dt);

                    var pollenNeeded = Math.Max(0, PollenEmitterTarget - nativePollenEmitters);
                    var produceToSpawn = Math.Min(pollenNeeded, (int) ((pollenNeeded * 3L + 4) / 5));
                    var traysToSpawn = pollenNeeded - produceToSpawn;
                    var produceProtos = new[]
                    {
                        "FoodApple", "FoodBanana", "FoodCarrot", "FoodTomato", "FoodPotato",
                        "FoodOrange", "FoodLime", "FoodCorn", "FoodGarlic",
                    };
                    var produceSpawned = 0;
                    var traysSpawned = 0;

                    for (var i = 0; i < produceToSpawn; i++)
                    {
                        var coord = Offset(spawns[i % spawns.Length], (i % 7 - 3) * 0.09f, ((i / 7) % 7 - 3) * 0.09f);
                        var uid = entMan.SpawnAttachedTo(produceProtos[i % produceProtos.Length], coord);
                        if (!entMan.HasComponent<EmitPollenComponent>(uid))
                            throw new Exception($"Produce prototype {produceProtos[i % produceProtos.Length]} did not get EmitPollen");
                        produceSpawned++;
                    }

                    for (var i = 0; i < traysToSpawn; i++)
                    {
                        var coord = Offset(spawns[(i + produceToSpawn) % spawns.Length], (i % 5 - 2) * 0.35f, 0.6f);
                        var uid = entMan.SpawnAttachedTo("hydroponicsTray", coord);
                        if (!entMan.HasComponent<PlantHolderComponent>(uid))
                            throw new Exception("hydroponicsTray missing PlantHolderComponent");
                        if (!entMan.HasComponent<EmitPollenComponent>(uid))
                            throw new Exception("hydroponicsTray did not get EmitPollenComponent on MapInit");
                        traysSpawned++;
                    }

                    var markerNeeded = Math.Max(0, PollenMarkerTarget - nativePollenMarkers);
                    var markerSpawned = 0;
                    for (var i = 0; i < markerNeeded; i++)
                    {
                        var coord = Offset(spawns[i % spawns.Length], (i % 9 - 4) * 0.12f, (i % 11 - 5) * 0.12f);
                        var markerUid = entMan.SpawnAttachedTo(null, coord);
                        var marker = entMan.AddComponent<PollenMarkerComponent>(markerUid);
                        marker.ScentId = "FoodApple";
                        marker.ContainedIn = null;
                        markerSpawned++;
                    }

                    var allEmitters = new List<EntityUid>();
                    var emitterQuery = entMan.EntityQueryEnumerator<EmitPollenComponent>();
                    while (emitterQuery.MoveNext(out var uid, out var emitter))
                    {
                        emitter.EmitInterval = 30f;
                        emitter.MinEmitInterval = 30f;
                        emitter.EmitIntervalVariance = 0f;
                        allEmitters.Add(uid);
                    }
                    allEmitters.Sort((a, b) => a.Id.CompareTo(b.Id));

                    var emitBase = pollenNow + measurementStart + TimeSpan.FromSeconds(0.2);
                    for (var i = 0; i < allEmitters.Count; i++)
                    {
                        var emitter = entMan.GetComponent<EmitPollenComponent>(allEmitters[i]);
                        emitter.NextEmitTime = emitBase + TimeSpan.FromSeconds(i * 0.05);
                    }

                    var allMarkers = new List<EntityUid>();
                    var markerQuery = entMan.EntityQueryEnumerator<PollenMarkerComponent>();
                    while (markerQuery.MoveNext(out var uid, out _))
                        allMarkers.Add(uid);
                    allMarkers.Sort((a, b) => a.Id.CompareTo(b.Id));

                    var expireBase = pollenNow + measurementStart + TimeSpan.FromSeconds(0.5);
                    for (var i = 0; i < allMarkers.Count; i++)
                    {
                        var marker = entMan.GetComponent<PollenMarkerComponent>(allMarkers[i]);
                        marker.ExpiresAt = expireBase + TimeSpan.FromSeconds(i * 0.1);
                    }

                    var processDeletions = typeof(EntityManager)
                        .GetMethod("ProcessQueueudDeletions", BindingFlags.Instance | BindingFlags.NonPublic)
                        ?? throw new InvalidOperationException("EntityManager.ProcessQueueudDeletions not found");
                    void ProcessQueuedDeletions() => processDeletions.Invoke(entMan, null);

                    for (var w = 0; w < warmupTicks; w++)
                    {
                        timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                        pollenSys.Update(dt);
                        ProcessQueuedDeletions();
                    }

                    var pollenSamples = new double[measureTicks];
                    long pollenAlloc = 0;
                    double pollenCpuMs = 0;
                    long pollenEmitted = 0;
                    long pollenExpired = 0;
                    var pollenPrevious = CollectPollenMarkers(entMan);
                    var pollenStartCount = pollenPrevious.Count;

                    for (var t = 0; t < measureTicks; t++)
                    {
                        timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                        var b0 = GC.GetAllocatedBytesForCurrentThread();
                        var cpu0 = proc.TotalProcessorTime;
                        var t0 = Stopwatch.GetTimestamp();
                        pollenSys.Update(dt);
                        var us = TicksToUs(Stopwatch.GetTimestamp() - t0);
                        var cpu1 = proc.TotalProcessorTime;
                        var b1 = GC.GetAllocatedBytesForCurrentThread();
                        ProcessQueuedDeletions();

                        var current = CollectPollenMarkers(entMan);
                        foreach (var uid in current)
                        {
                            if (!pollenPrevious.Contains(uid))
                                pollenEmitted++;
                        }
                        foreach (var uid in pollenPrevious)
                        {
                            if (!current.Contains(uid))
                                pollenExpired++;
                        }
                        pollenPrevious = current;

                        pollenSamples[t] = us;
                        pollenAlloc += Math.Max(0, b1 - b0);
                        pollenCpuMs += (cpu1 - cpu0).TotalMilliseconds;
                    }

                    var pollenEndCount = pollenPrevious.Count;
                    var pollenRow = new RowResult("PollenEmitterSystem", pollenSamples, pollenAlloc, pollenCpuMs);
                    rows.Add(pollenRow);

                    // ------------------------------------------------------------
                    // 4. IgnitionSourceSystem — 600 unlit + 5 ignited
                    // ------------------------------------------------------------
                    var nativeIgnitionUnlit = 0;
                    var nativeIgnitionLit = 0;
                    var ignitionQuery = entMan.EntityQueryEnumerator<IgnitionSourceComponent>();
                    while (ignitionQuery.MoveNext(out _, out var ignitionComp))
                    {
                        if (ignitionComp.Ignited)
                            nativeIgnitionLit++;
                        else
                            nativeIgnitionUnlit++;
                    }

                    for (var i = 0; i < IgnitionUnlitToSpawn; i++)
                    {
                        var baseCoord = spawns[(i / 5) % spawns.Length];
                        var coord = Offset(baseCoord, (i % 5 - 2) * 0.15f, ((i / 5) % 5 - 2) * 0.15f);
                        var uid = entMan.SpawnAttachedTo(null, coord);
                        var comp = entMan.AddComponent<IgnitionSourceComponent>(uid);
                        ignitionSys.SetIgnited((uid, comp), false);
                    }

                    for (var i = 0; i < IgnitionLitToSpawn; i++)
                    {
                        var coord = Offset(spawns[i % spawns.Length], 0.2f * i, 0.25f);
                        var uid = entMan.SpawnAttachedTo(null, coord);
                        var comp = entMan.AddComponent<IgnitionSourceComponent>(uid);
                        ignitionSys.SetIgnited((uid, comp), true);
                    }

                    var totalIgnitionUnlit = 0;
                    var totalIgnitionLit = 0;
                    var ignitionCountQuery = entMan.EntityQueryEnumerator<IgnitionSourceComponent>();
                    while (ignitionCountQuery.MoveNext(out _, out var ignitionComp))
                    {
                        if (ignitionComp.Ignited)
                            totalIgnitionLit++;
                        else
                            totalIgnitionUnlit++;
                    }

                    var ignitionRow = MeasureSystem(
                        "IgnitionSourceSystem",
                        warmupTicks,
                        measureTicks,
                        dt,
                        timing,
                        ignitionSys.Update);
                    rows.Add(ignitionRow);

                    // ------------------------------------------------------------
                    // 5. SolutionInjectWhileEmbeddedSystem — 300 unembedded + 4 embedded
                    // ------------------------------------------------------------
                    var nativeInjectUnembedded = 0;
                    var nativeInjectEmbedded = 0;
                    var nativeInjectQuery = entMan.EntityQueryEnumerator<SolutionInjectWhileEmbeddedComponent, EmbeddableProjectileComponent>();
                    while (nativeInjectQuery.MoveNext(out _, out _, out var nativeProj))
                    {
                        if (nativeProj.EmbeddedIntoUid == null)
                            nativeInjectUnembedded++;
                        else
                            nativeInjectEmbedded++;
                    }

                    var injectStart = timing.CurTime;
                    var embeddedToSpawn = Math.Max(0, InjectEmbeddedTarget - nativeInjectEmbedded);
                    var unembeddedToSpawn = Math.Max(0, InjectUnembeddedTarget - nativeInjectUnembedded);
                    var embedTargets = new List<EntityUid>(embeddedToSpawn);
                    for (var i = 0; i < embeddedToSpawn; i++)
                    {
                        var target = entMan.SpawnAttachedTo("MobHuman", spawns[(i + 1) % spawns.Length]);
                        if (!entMan.HasComponent<Content.Shared.Body.Components.BloodstreamComponent>(target))
                            throw new Exception($"MobHuman {target} has no BloodstreamComponent");
                        embedTargets.Add(target);
                    }

                    for (var i = 0; i < unembeddedToSpawn; i++)
                    {
                        var coord = Offset(spawns[i % spawns.Length], (i % 7 - 3) * 0.12f, ((i / 7) % 7 - 3) * 0.12f);
                        var uid = entMan.SpawnAttachedTo("Syringe", coord);
                        if (!entMan.TryGetComponent<SolutionInjectWhileEmbeddedComponent>(uid, out var injectComp) ||
                            !entMan.TryGetComponent<EmbeddableProjectileComponent>(uid, out var projComp))
                        {
                            throw new Exception($"Syringe prototype missing SolutionInjectWhileEmbedded/EmbeddableProjectile");
                        }

                        projComp.EmbeddedIntoUid = null;
                        injectComp.NextUpdate = injectStart + TimeSpan.FromSeconds(0.5 + (i % 10) * 0.05);
                    }

                    for (var i = 0; i < embeddedToSpawn; i++)
                    {
                        var coord = Offset(spawns[(i + 1) % spawns.Length], 0.15f, 0.15f);
                        var uid = entMan.SpawnAttachedTo("Syringe", coord);
                        var injectComp = entMan.GetComponent<SolutionInjectWhileEmbeddedComponent>(uid);
                        var projComp = entMan.GetComponent<EmbeddableProjectileComponent>(uid);
                        projComp.EmbeddedIntoUid = embedTargets[i];
                        injectComp.MaxInjections = 1000;
                        injectComp.Injections = 0;
                        injectComp.UpdateInterval = TimeSpan.FromSeconds(0.5);
                        injectComp.NextUpdate = injectStart + TimeSpan.FromSeconds(0.5 + i * 0.05);

                        Entity<SolutionComponent>? solEnt = null;
                        if (solSys.ResolveSolution(uid, "injector", ref solEnt, out var injectSolution))
                            injectSolution!.AddReagent(new ReagentId("Water", null), FixedPoint2.New(15));
                    }

                    var totalInjectUnembedded = 0;
                    var totalInjectEmbedded = 0;
                    var injectCountQuery = entMan.EntityQueryEnumerator<SolutionInjectWhileEmbeddedComponent, EmbeddableProjectileComponent>();
                    while (injectCountQuery.MoveNext(out _, out _, out var countProj))
                    {
                        if (countProj.EmbeddedIntoUid == null)
                            totalInjectUnembedded++;
                        else
                            totalInjectEmbedded++;
                    }

                    var injectRow = MeasureSystem(
                        "SolutionInjectWhileEmbeddedSystem",
                        warmupTicks,
                        measureTicks,
                        dt,
                        timing,
                        injectSys.Update);
                    rows.Add(injectRow);

                    // ------------------------------------------------------------
                    // 6. OreSiloSystem — 30 linked machines x 32p / 64p
                    // ------------------------------------------------------------
                    var nativeSiloCount = entMan.Count<OreSiloComponent>();
                    var nativeClientCount = entMan.Count<OreSiloClientComponent>();

                    var siloUid = entMan.SpawnAttachedTo("MachineMaterialSilo", spawns[0]);
                    if (!entMan.TryGetComponent<OreSiloComponent>(siloUid, out var siloComp))
                        throw new Exception("MachineMaterialSilo missing OreSiloComponent");

                    var clientUids = new List<EntityUid>();
                    var existingClients = entMan.EntityQueryEnumerator<OreSiloClientComponent>();
                    while (existingClients.MoveNext(out var uid, out _))
                        clientUids.Add(uid);
                    clientUids.Sort((a, b) => a.Id.CompareTo(b.Id));

                    var clientsToSpawn = Math.Max(0, OreSiloClientTarget - clientUids.Count);
                    for (var i = 0; i < clientsToSpawn; i++)
                    {
                        var coord = spawns[i % spawns.Length];
                        var uid = entMan.SpawnAttachedTo("MachineFlatpacker", coord);
                        if (!entMan.HasComponent<OreSiloClientComponent>(uid))
                            throw new Exception("MachineFlatpacker missing OreSiloClientComponent");
                        clientUids.Add(uid);
                    }

                    var linkedClients = 0;
                    var clientSiloField = typeof(OreSiloClientComponent).GetField(nameof(OreSiloClientComponent.Silo))
                                          ?? throw new InvalidOperationException("OreSiloClientComponent.Silo not found");
                    var siloClientsField = typeof(OreSiloComponent).GetField(nameof(OreSiloComponent.Clients))
                                           ?? throw new InvalidOperationException("OreSiloComponent.Clients not found");
                    var siloClients = (HashSet<EntityUid>) siloClientsField.GetValue(siloComp)!;
                    foreach (var uid in clientUids)
                    {
                        if (linkedClients >= OreSiloClientTarget)
                            break;

                        if (!entMan.TryGetComponent<OreSiloClientComponent>(uid, out var clientComp))
                            continue;

                        clientSiloField.SetValue(clientComp, (EntityUid?) siloUid);
                        siloClients.Add(uid);
                        linkedClients++;
                    }

                    var siloTotal = entMan.Count<OreSiloComponent>();
                    var actorMobs = new List<EntityUid>(OreSiloExtraActors);
                    for (var i = 0; i < OreSiloExtraActors; i++)
                    {
                        var coord = spawns[i % Math.Min(OreSiloClientTarget, spawns.Length)];
                        var actorMob = entMan.SpawnAttachedTo("MobHuman", coord);
                        actorMobs.Add(actorMob);
                    }

                    for (var i = 0; i < 32; i++)
                        playerMan.SetAttachedEntity(sessions[i], actorMobs[i]);

                    var actors32 = entMan.Count<ActorComponent>();
                    var oreSilo32Row = MeasureSystem(
                        "OreSiloSystem (32p x 30 clients)",
                        warmupTicks,
                        measureTicks,
                        dt,
                        timing,
                        oreSiloSys.Update);
                    rows.Add(oreSilo32Row);

                    for (var i = 32; i < OreSiloExtraActors; i++)
                        playerMan.SetAttachedEntity(sessions[i], actorMobs[i]);

                    var actors64 = entMan.Count<ActorComponent>();
                    var oreSilo64Row = MeasureSystem(
                        "OreSiloSystem (64p x 30 clients)",
                        warmupTicks,
                        measureTicks,
                        dt,
                        timing,
                        oreSiloSys.Update);
                    rows.Add(oreSilo64Row);

                    // ------------------------------------------------------------
                    // Output
                    // ------------------------------------------------------------
                    Console.WriteLine($"=== MidRoundTailQuickBench ({mapArg}, map={mapPath}, warmup={warmupTicks}, iters={measureTicks}, dt={dt:F2}s, seed={DefaultSeed}) ===");
                    Console.WriteLine($"Map: mainGrid={mainGrid}, warps={spawns.Length}, spreaderGrids={spreaderGrids}, biomeComponents={entMan.Count<BiomeComponent>()}");
                    Console.WriteLine();
                    PrintStatsHeader();
                    foreach (var row in rows)
                        PrintRow(row.Name, row);

                    Console.WriteLine(new string('-', 122));

                    RowResult Combine(string name, params RowResult[] selected)
                    {
                        var combined = new double[measureTicks];
                        long alloc = 0;
                        double cpu = 0;
                        foreach (var row in selected)
                        {
                            for (var t = 0; t < measureTicks; t++)
                                combined[t] += row.Samples[t];
                            alloc += row.TotalAlloc;
                            cpu += row.TotalCpuMs;
                        }
                        return new RowResult(name, combined, alloc, cpu);
                    }

                    var combinedIdle32 = Combine("Combined (Spreader=Idle, OreSilo=32p)", npcRow, idleSpreaderRow, pollenRow, oreSilo32Row, ignitionRow, injectRow);
                    var combinedIdle64 = Combine("Combined (Spreader=Idle, OreSilo=64p)", npcRow, idleSpreaderRow, pollenRow, oreSilo64Row, ignitionRow, injectRow);
                    var combinedActive32 = Combine("Combined (Spreader=Active, OreSilo=32p)", npcRow, activeSpreaderRow, pollenRow, oreSilo32Row, ignitionRow, injectRow);
                    var combinedActive64 = Combine("Combined (Spreader=Active, OreSilo=64p)", npcRow, activeSpreaderRow, pollenRow, oreSilo64Row, ignitionRow, injectRow);
                    PrintRow(combinedIdle32.Name, combinedIdle32);
                    PrintRow(combinedIdle64.Name, combinedIdle64);
                    PrintRow(combinedActive32.Name, combinedActive32);
                    PrintRow(combinedActive64.Name, combinedActive64);

                    Console.WriteLine();
                    Console.WriteLine("Details:");
                    Console.WriteLine($"  NPCUtilitySystem: owners={npcOwnerCount} (mice={mouseOwners}, xeno={xenoOwners}), spawned food={npcFoodCount}, drink={npcDrinkCount}, weapons={npcWeaponCount}, hostiles={npcHostileCount}; queries={npcQueryCalls} ({NpcQueriesPerTick}/tick), nonEmpty={npcNonEmpty}, entityHits={npcEntityHits}, us/query={npcRow.MeanUs / NpcQueriesPerTick:F2}, winnerSum(all)={npcWinnerSum}, winnerXor(tick0)={npcWinnerXorFirstTick}");
                    Console.WriteLine($"  SpreaderSystem: spreaderGrids={spreaderGrids}, clearedNativeActive={nativeActiveSpreaders}, idleActiveObserved={idleActiveObserved}, spawned={SpreaderActiveTarget} (Kudzu={kudzuSpawned}, MetalFoam={metalFoamSpawned}), activeBefore={activeSpreadersBefore}, activeAfter={activeSpreadersAfter}");
                    Console.WriteLine($"  PollenEmitterSystem: emitters={entMan.Count<EmitPollenComponent>()} (native={nativePollenEmitters}, produce={produceSpawned}, trays={traysSpawned}), markersStart={pollenStartCount} (native={nativePollenMarkers}, spawned={markerSpawned}), markersEnd={pollenEndCount}, emitted={pollenEmitted}, expired={pollenExpired}");
                    Console.WriteLine($"  OreSiloSystem: silos={siloTotal} (native={nativeSiloCount}, spawned=1), clients={entMan.Count<OreSiloClientComponent>()} (native={nativeClientCount}, spawned={clientsToSpawn}), linked={linkedClients}, actors32={actors32}, actors64={actors64}, dummySessions={sessions.Length}");
                    Console.WriteLine($"  IgnitionSourceSystem: nativeUnlit={nativeIgnitionUnlit}, nativeIgnited={nativeIgnitionLit}, spawnedUnlit={IgnitionUnlitToSpawn}, spawnedIgnited={IgnitionLitToSpawn}, totalUnlit={totalIgnitionUnlit}, totalIgnited={totalIgnitionLit}");
                    Console.WriteLine($"  SolutionInjectWhileEmbeddedSystem: nativeUnembedded={nativeInjectUnembedded}, nativeEmbedded={nativeInjectEmbedded}, spawnedUnembedded={unembeddedToSpawn}, spawnedEmbedded={embeddedToSpawn}, totalUnembedded={totalInjectUnembedded}, totalEmbedded={totalInjectEmbedded}");
                });
            }
            finally
            {
                await pair.CleanReturnAsync();
            }
        }
        finally
        {
            PoolManager.Shutdown();
        }
    }
}
