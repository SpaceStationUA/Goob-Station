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
using System.Threading;
using System.Threading.Tasks;
using Content.Goobstation.Common.CCVar;
using Content.IntegrationTests;
using Content.Server.Atmos.Components;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Pathfinding;
using Content.Server.NPC.Systems;
using Content.Shared.CCVar;
using Content.Shared.Doors.Components;
using Content.Shared.NPC;
using Content.Shared.Physics;
using Content.Shared.Warps;
using Robust.Server.GameObjects;
using Robust.Shared;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Random;
using Robust.Shared.Threading;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Content.Benchmarks;

/// <summary>
/// Headless Phase 0 profiler for the NPC triad:
/// NPCSystem/HTNSystem, NPCSteeringSystem, and PathfindingSystem.
/// </summary>
public static class NpcQuickBench
{
    private const int DefaultWarmupTicks = 40;
    private const int DefaultMeasureTicks = 120;
    private const float DefaultDt = 0.05f;
    private const int DefaultSeed = 42;
    private const int DefaultActiveNpcTarget = 250;
    private const int DefaultProdNpcMaxUpdates = 128;
    private const int DefaultSteadySteerers = 15;
    private const int DefaultStressSteerers = 80;
    private const int DefaultAStarPerTick = 12;
    private const int DefaultBfsPerTick = 8;
    private const int FloorSampleStride = 19;
    private const int MaxFloorCandidates = 2400;
    private const PathFlags PathfindingRequestFlags =
        PathFlags.Interact | PathFlags.Prying | PathFlags.Climbing | PathFlags.Smashing;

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

    private static int GetEnvNonNegInt(string name, int fallback)
    {
        var raw = Environment.GetEnvironmentVariable(name);
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var val) && val >= 0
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
        Console.WriteLine($"{"System",-30} | {"mean us",9} | {"p50 us",9} | {"p95 us",9} | {"p99 us",9} | {"max us",9} | {"alloc B/t",10}");
        Console.WriteLine(new string('-', 102));
    }

    private static void PrintStatsRow(string name, double[] samplesUs, long totalAlloc, int count)
    {
        if (count <= 0)
        {
            Console.WriteLine($"{name,-30} | {"n/a",9} | {"n/a",9} | {"n/a",9} | {"n/a",9} | {"n/a",9} | {"n/a",10}");
            return;
        }

        var sorted = (double[]) samplesUs.Clone();
        Array.Sort(sorted);
        var mean = sorted.Average();
        Console.WriteLine($"{name,-30} | {mean,9:F1} | {Percentile(sorted, 0.50),9:F1} | {Percentile(sorted, 0.95),9:F1} | {Percentile(sorted, 0.99),9:F1} | {sorted[^1],9:F1} | {(double) totalAlloc / count,10:F0}");
    }

    private static double[] Summarize(double[] samples, out double mean, out double p50, out double p95, out double p99, out double max)
    {
        var sorted = (double[]) samples.Clone();
        Array.Sort(sorted);
        mean = sorted.Length > 0 ? sorted.Average() : 0.0;
        p50 = Percentile(sorted, 0.50);
        p95 = Percentile(sorted, 0.95);
        p99 = Percentile(sorted, 0.99);
        max = sorted.Length > 0 ? sorted[^1] : 0.0;
        return sorted;
    }

    private static int ScatterHash(Vector2 pos)
    {
        var x = (int) MathF.Round(pos.X * 4f);
        var y = (int) MathF.Round(pos.Y * 4f);
        var h = unchecked((uint) x * 73856093u ^ (uint) y * 19349663u);
        return unchecked((int) (h ^ (h >> 13)));
    }

    private sealed class AnchorSet
    {
        public readonly List<EntityCoordinates> Coords = new();
        public readonly List<Vector2> Positions = new();
        public int WarpAnchors;
        public int FloorAnchors;
        public int WarpsSeen;
        public int TilesSeen;
        public int PolyHits;
        public int FreePolyHits;
        public int GridChunks;
    }

    private sealed class PathQueueMonitor
    {
        private readonly List<PathRequest> _requests;

        public PathQueueMonitor(PathfindingSystem pathfinding)
        {
            var field = typeof(PathfindingSystem).GetField("_pathRequests", BindingFlags.Instance | BindingFlags.NonPublic)
                        ?? throw new InvalidOperationException("PathfindingSystem._pathRequests not found");
            _requests = (List<PathRequest>) field.GetValue(pathfinding)!;
        }

        public int Count => _requests.Count;

        public HashSet<PathRequest> Snapshot() => new(_requests);

        public (int Completed, int Added, int PathOk, int PathNo) Diff(HashSet<PathRequest> before)
        {
            var completed = 0;
            var pathOk = 0;
            var pathNo = 0;
            var stillPresent = new HashSet<PathRequest>(_requests.Count);
            foreach (var req in _requests)
                stillPresent.Add(req);

            foreach (var req in before)
            {
                if (stillPresent.Contains(req))
                    continue;

                completed++;
                if (req.Task.IsCompletedSuccessfully)
                {
#pragma warning disable RA0004
                    if (req.Task.Result == PathResult.Path)
                        pathOk++;
                    else
                        pathNo++;
#pragma warning restore RA0004
                }
                else
                {
                    pathNo++;
                }
            }

            var added = 0;
            foreach (var req in _requests)
            {
                if (!before.Contains(req))
                    added++;
            }

            return (completed, added, pathOk, pathNo);
        }
    }

    private sealed class SteeringAccess
    {
        private readonly FieldInfo _activeCountField;

        public SteeringAccess()
        {
            _activeCountField = typeof(NPCSteeringSystem).GetField("_activeSteeringCount", BindingFlags.Instance | BindingFlags.NonPublic)
                                ?? throw new InvalidOperationException("NPCSteeringSystem._activeSteeringCount not found");
        }

        public int GetActiveCount(NPCSteeringSystem steeringSystem) => (int) _activeCountField.GetValue(steeringSystem)!;
    }

    private sealed class Steerer
    {
        public readonly EntityUid Uid;
        public readonly EntityCoordinates[] Targets;
        public readonly double StuckTimeoutSeconds;
        public int Generation;

        public Steerer(EntityUid uid, EntityCoordinates[] targets, double stuckTimeoutSeconds)
        {
            Uid = uid;
            Targets = targets;
            StuckTimeoutSeconds = stuckTimeoutSeconds;
        }
    }

    private static AnchorSet BuildAnchors(
        IEntityManager entMan,
        EntityUid mainGrid,
        PathfindingSystem pathSys,
        SharedMapSystem mapSys)
    {
        var result = new AnchorSet();
        var gridComp = entMan.GetComponent<MapGridComponent>(mainGrid);
        var seen = new HashSet<(int, int)>();
        var raw = new List<(Vector2 Pos, EntityCoordinates Coords, bool IsWarp)>();

        void TryAdd(EntityCoordinates coord, bool isWarp)
        {
            result.PolyHits++;
            var poly = pathSys.GetPoly(coord);
            if (poly == null)
                return;
            if (!poly.IsValid() || !poly.Data.IsFreeSpace)
                return;

            result.FreePolyHits++;
            var pos = poly.Box.Center;
            var key = ((int) MathF.Round(pos.X * 4f), (int) MathF.Round(pos.Y * 4f));
            if (!seen.Add(key))
                return;

            raw.Add((pos, poly.Coordinates, isWarp));
            if (isWarp)
                result.WarpAnchors++;
            else
                result.FloorAnchors++;
        }

        var warpQuery = entMan.EntityQueryEnumerator<WarpPointComponent, TransformComponent>();
        while (warpQuery.MoveNext(out var uid, out _, out var xform))
        {
            result.WarpsSeen++;
            if (xform.GridUid == mainGrid)
                TryAdd(xform.Coordinates, true);
        }

        if (entMan.TryGetComponent<GridPathfindingComponent>(mainGrid, out var gridPath))
            result.GridChunks = gridPath.Chunks.Count;

        var candidates = 0;
        var sampled = 0;
        foreach (var tile in mapSys.GetAllTiles(mainGrid, gridComp))
        {
            result.TilesSeen++;
            candidates++;
            if (candidates % FloorSampleStride != 0)
                continue;

            TryAdd(mapSys.GridTileToLocal(mainGrid, gridComp, tile.GridIndices), false);
            sampled++;
            if (sampled >= MaxFloorCandidates)
                break;
        }

        raw.Sort((a, b) =>
        {
            var ha = ScatterHash(a.Pos);
            var hb = ScatterHash(b.Pos);
            var cmp = ha.CompareTo(hb);
            if (cmp != 0)
                return cmp;
            var cmpY = a.Pos.Y.CompareTo(b.Pos.Y);
            return cmpY != 0 ? cmpY : a.Pos.X.CompareTo(b.Pos.X);
        });

        foreach (var (pos, coords, _) in raw)
        {
            result.Positions.Add(pos);
            result.Coords.Add(coords);
        }

        return result;
    }

    private static EntityCoordinates[] BuildSteererTargets(PathfindingSystem pathSys, EntityCoordinates startCoord, int count)
    {
        var startPoly = pathSys.GetPoly(startCoord);
        if (startPoly == null || !startPoly.IsValid())
            return Array.Empty<EntityCoordinates>();

        const int maxDepth = 24;
        const int maxVisited = 500;
        const int minDepth = 8;

        var visited = new HashSet<PathPoly> { startPoly };
        var queue = new Queue<(PathPoly Poly, int Depth)>();
        queue.Enqueue((startPoly, 0));
        var candidates = new List<(int Depth, PathPoly Poly)>();

        static bool Traversable(PathPoly poly)
        {
            if (!poly.IsValid())
                return false;
            if (poly.Data.IsFreeSpace)
                return true;
            return (poly.Data.Flags & (PathfindingBreadcrumbFlag.Door |
                                       PathfindingBreadcrumbFlag.Climb)) != 0;
        }

        while (queue.Count > 0 && visited.Count < maxVisited)
        {
            var (poly, depth) = queue.Dequeue();
            if (depth >= minDepth && poly.Data.IsFreeSpace)
                candidates.Add((depth, poly));

            if (depth >= maxDepth)
                continue;

            var neighbors = poly.Neighbors
                .Where(Traversable)
                .OrderBy(n => n.ChunkOrigin.X)
                .ThenBy(n => n.ChunkOrigin.Y)
                .ThenBy(n => n.TileIndex)
                .ToArray();

            foreach (var neighbor in neighbors)
            {
                if (visited.Add(neighbor))
                    queue.Enqueue((neighbor, depth + 1));
            }
        }

        if (candidates.Count == 0)
            return Array.Empty<EntityCoordinates>();

        candidates.Sort((a, b) =>
        {
            var cmp = a.Depth.CompareTo(b.Depth);
            if (cmp != 0) return cmp;
            cmp = a.Poly.ChunkOrigin.X.CompareTo(b.Poly.ChunkOrigin.X);
            if (cmp != 0) return cmp;
            cmp = a.Poly.ChunkOrigin.Y.CompareTo(b.Poly.ChunkOrigin.Y);
            if (cmp != 0) return cmp;
            return a.Poly.TileIndex.CompareTo(b.Poly.TileIndex);
        });

        var take = Math.Min(count, candidates.Count);
        var result = new EntityCoordinates[take];
        for (var i = 0; i < take; i++)
        {
            var idx = take > 1
                ? (int) Math.Round((double) i * (candidates.Count - 1) / (take - 1))
                : 0;
            result[i] = candidates[idx].Poly.Coordinates;
        }

        return result;
    }

    private static int[] FindFarAnchors(AnchorSet anchors, int anchorIndex, int count)
    {
        var origin = anchors.Positions[anchorIndex];
        var best = new List<(float DistSq, int Index)>(count);

        for (var i = 0; i < anchors.Positions.Count; i++)
        {
            if (i == anchorIndex)
                continue;

            var distSq = Vector2.DistanceSquared(origin, anchors.Positions[i]);
            if (best.Count < count)
            {
                best.Add((distSq, i));
                if (best.Count == count)
                    best.Sort((a, b) => b.DistSq.CompareTo(a.DistSq));
                continue;
            }

            if (distSq <= best[^1].DistSq)
                continue;

            best[^1] = (distSq, i);
            best.Sort((a, b) => b.DistSq.CompareTo(a.DistSq));
        }

        return best.Select(x => x.Index).ToArray();
    }

    private static void RepairSteerers(
        IEntityManager entMan,
        NPCSteeringSystem steeringSys,
        List<Steerer> steerers,
        TimeSpan curTime)
    {
        foreach (var steerer in steerers)
        {
            var needsRepair = !entMan.TryGetComponent<NPCSteeringComponent>(steerer.Uid, out var comp)
                              || comp.Status != SteeringStatus.Moving;

            if (!needsRepair && comp!.Pathfind)
                continue;

            if (!needsRepair && curTime > TimeSpan.Zero &&
                (curTime - comp!.LastStuckTime).TotalSeconds > steerer.StuckTimeoutSeconds)
            {
                needsRepair = true;
            }

            if (!needsRepair)
                continue;

            if (entMan.HasComponent<NPCSteeringComponent>(steerer.Uid))
                steeringSys.Unregister(steerer.Uid);

            steerer.Generation++;
            var target = steerer.Targets[steerer.Generation % steerer.Targets.Length];
            comp = steeringSys.Register(steerer.Uid, target);
            comp.Status = SteeringStatus.Moving;
            comp.FailedPathCount = 0;
            comp.DirectMove = false;
            comp.ArriveOnLineOfSight = false;
            comp.Flags = PathfindingRequestFlags;
        }
    }

    private static void EnableNavFlags(IEntityManager entMan, EntityUid uid)
    {
        if (!entMan.TryGetComponent<HTNComponent>(uid, out var htn))
            return;

        htn.Blackboard.SetValue(NPCBlackboard.NavPry, true);
        htn.Blackboard.SetValue(NPCBlackboard.NavSmash, true);
        htn.Blackboard.SetValue(NPCBlackboard.NavClimb, true);
        htn.Blackboard.SetValue(NPCBlackboard.NavInteract, true);
    }

    private static List<Steerer> CreateSteerers(
        IEntityManager entMan,
        NPCSteeringSystem steeringSys,
        PathfindingSystem pathSys,
        AnchorSet anchors,
        List<EntityUid> pool,
        int count)
    {
        var result = new List<Steerer>(count);
        for (var i = 0; i < pool.Count && result.Count < count; i++)
        {
            var uid = pool[i];
            var anchorIndex = i % anchors.Coords.Count;
            var targets = BuildSteererTargets(pathSys, anchors.Coords[anchorIndex], 6);
            if (targets.Length == 0)
                continue;

            var stuckTimeout = 1.4 + (i % 16) * 0.09;
            var steerer = new Steerer(uid, targets, stuckTimeout);
            steerer.Generation = 0;
            var comp = steeringSys.Register(uid, targets[0]);
            comp.Status = SteeringStatus.Moving;
            comp.Flags = PathfindingRequestFlags;
            result.Add(steerer);
        }

        return result;
    }

    private static void CompletePendingPaths(
        List<Task<PathResultEvent>> pending,
        ref int completed,
        ref int pathSuccesses,
        ref int pathFailures)
    {
        for (var i = pending.Count - 1; i >= 0; i--)
        {
            var task = pending[i];
            if (!task.IsCompleted)
                continue;

            pending.RemoveAt(i);
            if (task.IsFaulted)
                throw new AggregateException(task.Exception!);

            completed++;
            if (!task.IsCompletedSuccessfully)
            {
                pathFailures++;
                continue;
            }

#pragma warning disable RA0004
            if (task.Result.Result == PathResult.Path)
                pathSuccesses++;
            else
                pathFailures++;
#pragma warning restore RA0004
        }
    }

    private static void DrainWarmup(PathfindingSystem pathSys, IGameTiming timing, float dt,
        List<Task<PathResultEvent>> pending)
    {
        int completed = 0, ok = 0, failed = 0;
        for (var i = 0; i < 500 && pending.Count > 0; i++)
        {
            timing.CurTick = new GameTick(timing.CurTick.Value + 1);
            pathSys.Update(dt);
            CompletePendingPaths(pending, ref completed, ref ok, ref failed);
        }

        if (pending.Count != 0)
            throw new InvalidOperationException($"Path warmup left {pending.Count} pending queries.");
    }

    private sealed class NativePathProbe
    {
        private readonly PathfindingSystem _pathSys;
        private readonly MethodInfo? _resetCounters;
        private readonly PropertyInfo? _nativeAStarRuns;
        private readonly PropertyInfo? _nativeBfsRuns;
        private readonly PropertyInfo? _csharpSoAAStarRuns;
        private readonly PropertyInfo? _csharpSoABfsRuns;
        private readonly PropertyInfo? _shadowChecks;
        private readonly PropertyInfo? _shadowMismatches;
        private readonly PropertyInfo? _shadowMaxCostDiff;
        private readonly PropertyInfo? _fallbacks;

        public NativePathProbe(PathfindingSystem pathSys)
        {
            _pathSys = pathSys;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            _resetCounters = typeof(PathfindingSystem).GetMethod("ResetNativeCounters", flags);
            _nativeAStarRuns = typeof(PathfindingSystem).GetProperty("NativeAStarRuns", flags);
            _nativeBfsRuns = typeof(PathfindingSystem).GetProperty("NativeBfsRuns", flags);
            _csharpSoAAStarRuns = typeof(PathfindingSystem).GetProperty("CSharpSoAAStarRuns", flags);
            _csharpSoABfsRuns = typeof(PathfindingSystem).GetProperty("CSharpSoABfsRuns", flags);
            _shadowChecks = typeof(PathfindingSystem).GetProperty("NativeShadowChecks", flags);
            _shadowMismatches = typeof(PathfindingSystem).GetProperty("NativeShadowMismatches", flags);
            _shadowMaxCostDiff = typeof(PathfindingSystem).GetProperty("NativeShadowMaxCostDiff", flags);
            _fallbacks = typeof(PathfindingSystem).GetProperty("NativeFallbacks", flags);
        }

        public void ResetCounters() => _resetCounters?.Invoke(_pathSys, null);


        private long ReadLong(PropertyInfo? property)
        {
            if (property == null)
                return 0;
            var value = property.GetValue(_pathSys);
            return value == null ? 0 : Convert.ToInt64(value, CultureInfo.InvariantCulture);
        }

        private float ReadFloat(PropertyInfo? property)
        {
            if (property == null)
                return 0f;
            var value = property.GetValue(_pathSys);
            return value == null ? 0f : Convert.ToSingle(value, CultureInfo.InvariantCulture);
        }

        public NativeCounters Snapshot()
        {
            return new NativeCounters(
                ReadLong(_nativeAStarRuns),
                ReadLong(_nativeBfsRuns),
                ReadLong(_csharpSoAAStarRuns),
                ReadLong(_csharpSoABfsRuns),
                ReadLong(_shadowChecks),
                ReadLong(_shadowMismatches),
                ReadFloat(_shadowMaxCostDiff),
                ReadLong(_fallbacks));
        }
    }

    private readonly record struct NativeCounters(
        long NativeAStarRuns,
        long NativeBfsRuns,
        long CSharpSoAAStarRuns,
        long CSharpSoABfsRuns,
        long ShadowChecks,
        long ShadowMismatches,
        float ShadowMaxCostDiff,
        long Fallbacks);

    private sealed class CompareScenarioStats
    {
        public double MeanUs;
        public double P50Us;
        public double P95Us;
        public double P99Us;
        public double MaxUs;
        public double UsPerPath;
        public double AllocBytesPerTick;
        public double GridAvgUs;
        public double GridMaxUs;
        public double GridAllocBytes;
        public long Submitted;
        public long Completed;
        public long PathOk;
        public long PathNo;
        public NativeCounters Counters;
    }

    private sealed class CompareModeStats
    {
        public int Mode;
        public CompareScenarioStats A = new();
        public CompareScenarioStats C1 = new();
        public CompareScenarioStats C2 = new();
        public NativeCounters AggregateCounters;
    }

    private static async Task RunPathCompareAsync(string mapArg)
    {
#if !DEBUG
        ProgramShared.PathOffset = "";
#endif
        var mapPath = ResolveMapPath(mapArg);
        var warmupTicks = GetEnvInt("NPC_WARMUP", DefaultWarmupTicks);
        var measureTicks = GetEnvInt("NPC_ITERS", DefaultMeasureTicks);
        var threadParallel = GetEnvNonNegInt("NPC_PARALLEL", 0);
        var dt = DefaultDt;

        PoolManager.Startup();
        try
        {
            var logOut = Environment.GetEnvironmentVariable("NPC_DEBUG") != null ? Console.Out : StreamWriter.Null;
            var pair = await PoolManager.GetServerClient(
                new PoolSettings { Connected = true, Dirty = true },
                testContext: new ExternalTestContext($"NpcQuickBenchCompare_{mapArg}", logOut));
            try
            {
                var entMan = pair.Server.ResolveDependency<IEntityManager>();
                var timing = pair.Server.ResolveDependency<IGameTiming>();
                var rng = pair.Server.ResolveDependency<IRobustRandom>();
                pair.Server.CfgMan.SetCVar(CVars.NetPVS, true);
                pair.Server.CfgMan.SetCVar(CVars.NetTickrate, 20);
                pair.Server.CfgMan.SetCVar(CVars.ThreadParallelCount, threadParallel);
                pair.Server.CfgMan.SetCVar(GoobCVars.DisablePathfinding, false);
                pair.Server.CfgMan.SetCVar(CCVars.NPCMaxUpdates, DefaultProdNpcMaxUpdates);
                pair.Server.CfgMan.SetCVar(PathfindingNativeCVars.PathNative, 0);
                rng.SetSeed(DefaultSeed);

                EntityUid mainGrid = default;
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
                });

                var anchors = new AnchorSet();
                for (var attempt = 0; attempt < 4; attempt++)
                {
                    await pair.Server.WaitRunTicks(attempt == 0 ? 20 : 10);
                    await pair.Server.WaitPost(() =>
                    {
                        var pathSys = entMan.System<PathfindingSystem>();
                        var mapSys = entMan.System<SharedMapSystem>();
                        var collected = BuildAnchors(entMan, mainGrid, pathSys, mapSys);
                        if (collected.Coords.Count >= anchors.Coords.Count)
                            anchors = collected;
                    });

                    if (anchors.Coords.Count >= 250)
                        break;
                }

                if (anchors.Coords.Count == 0)
                    throw new Exception($"Could not discover any valid walkable anchors on {mapPath}");

                var parallelCount = pair.Server.ResolveDependency<IParallelManager>().ParallelProcessCount;

                await pair.Server.WaitPost(() =>
                {
                    var npcSys = entMan.System<NPCSystem>();
                    var steeringSys = entMan.System<NPCSteeringSystem>();
                    var pathSys = entMan.System<PathfindingSystem>();
                    var mapSys = entMan.System<SharedMapSystem>();
                    var physicsSys = entMan.System<SharedPhysicsSystem>();
                    var steeringAccess = new SteeringAccess();
                    var pathQueue = new PathQueueMonitor(pathSys);
                    var probe = new NativePathProbe(pathSys);
                    var gridComp = entMan.GetComponent<MapGridComponent>(mainGrid);
                    var gridPath1 = entMan.GetComponent<GridPathfindingComponent>(mainGrid);

                    var nativeActive = entMan.Count<ActiveNPCComponent>();
                    var targetTotal = Math.Max(nativeActive, DefaultActiveNpcTarget);
                    var toSpawn = Math.Max(0, targetTotal - nativeActive);
                    var spawned = new List<EntityUid>(toSpawn);
                    var idleRoot = new HTNCompoundTask { Task = "IdleSpinCompound" };
                    for (var i = 0; i < toSpawn; i++)
                    {
                        var coord = anchors.Coords[i % anchors.Coords.Count];
                        var uid = entMan.SpawnAttachedTo("MobCockroach", coord);
                        if (!entMan.TryGetComponent<HTNComponent>(uid, out var htn))
                            throw new Exception($"Spawned MobCockroach {uid} has no HTNComponent");
                        htn.RootTask = idleRoot;
                        if (!entMan.HasComponent<ActiveNPCComponent>(uid))
                            npcSys.WakeNPC(uid, htn);
                        EnableNavFlags(entMan, uid);
                        spawned.Add(uid);
                    }

                    var htnSys = entMan.System<HTNSystem>();
                    var activeHtns = new List<(EntityUid Uid, HTNComponent Comp)>();
                    var activeQuery = entMan.EntityQueryEnumerator<ActiveNPCComponent, HTNComponent>();
                    while (activeQuery.MoveNext(out var uid, out _, out var htn))
                        activeHtns.Add((uid, htn));
                    foreach (var (uid, htn) in activeHtns)
                    {
                        if (htn.Enabled)
                        {
                            if (htn.RootTask.Task != "IdleSpinCompound" || htn.Plan != null || htn.PlanningJob != null)
                            {
                                var ent = new Entity<HTNComponent>(uid, htn);
                                htnSys.SetHTNEnabled(ent, false);
                                htn.RootTask = idleRoot;
                                htnSys.SetHTNEnabled(ent, true);
                            }
                        }
                        EnableNavFlags(entMan, uid);
                    }

                    var leftoverSteerers = new List<EntityUid>();
                    var leftoverQuery = entMan.EntityQueryEnumerator<NPCSteeringComponent>();
                    while (leftoverQuery.MoveNext(out var uid, out _))
                        leftoverSteerers.Add(uid);
                    foreach (var uid in leftoverSteerers)
                        steeringSys.Unregister(uid);

                    var pathFlags = PathfindingRequestFlags;
                    var pathPairCount = Math.Min(32, Math.Max(1, anchors.Coords.Count));
                    var aStarPairs = new List<(EntityCoordinates Start, EntityCoordinates End, float Dist)>(pathPairCount);
                    for (var i = 0; i < pathPairCount; i++)
                    {
                        var startIdx = (int) ((long) i * anchors.Coords.Count / pathPairCount);
                        var far = FindFarAnchors(anchors, startIdx, 1);
                        var endIdx = far.Length > 0 ? far[0] : (startIdx + 1) % anchors.Coords.Count;
                        var dist = Vector2.Distance(anchors.Positions[startIdx], anchors.Positions[endIdx]);
                        aStarPairs.Add((anchors.Coords[startIdx], anchors.Coords[endIdx], dist));
                    }

                    var bfsSources = new List<EntityUid>();
                    for (var i = 0; i < DefaultBfsPerTick && spawned.Count > 0; i++)
                    {
                        var idx = (int) ((long) i * spawned.Count / DefaultBfsPerTick);
                        bfsSources.Add(spawned[idx % spawned.Count]);
                    }

                    var pathCollision = physicsSys.GetHardCollision(spawned.Count > 0 ? spawned[0] : EntityUid.Invalid);
                    var updateGridMethod = typeof(PathfindingSystem).GetMethod("UpdateGrid", BindingFlags.Instance | BindingFlags.NonPublic)
                                           ?? throw new InvalidOperationException("PathfindingSystem.UpdateGrid not found");
                    var updateGrid = (Action<ParallelOptions>) Delegate.CreateDelegate(typeof(Action<ParallelOptions>), pathSys, updateGridMethod);
                    var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = parallelCount };

                    var doorEntries = new List<(EntityUid Uid, PhysicsComponent Phys, bool InitialCollide, Vector2i Chunk, Vector2i Tile)>();
                    var doorQuery = entMan.EntityQueryEnumerator<DoorComponent, PhysicsComponent, TransformComponent>();
                    while (doorQuery.MoveNext(out var uid, out _, out var phys, out var xf))
                    {
                        if (xf.GridUid != mainGrid || !phys.Initialized)
                            continue;
                        var tile = mapSys.TileIndicesFor(mainGrid, gridComp, xf.Coordinates);
                        if (tile.X % SharedPathfindingSystem.ChunkSize == 7 || tile.Y % SharedPathfindingSystem.ChunkSize == 7)
                            continue;
                        var chunk = new Vector2i(
                            (int) MathF.Floor(tile.X / (float) SharedPathfindingSystem.ChunkSize),
                            (int) MathF.Floor(tile.Y / (float) SharedPathfindingSystem.ChunkSize));
                        doorEntries.Add((uid, phys, phys.CanCollide, chunk, tile));
                    }
                    doorEntries.Sort((a, b) =>
                    {
                        var cmp = a.Chunk.X.CompareTo(b.Chunk.X);
                        if (cmp != 0) return cmp;
                        cmp = a.Chunk.Y.CompareTo(b.Chunk.Y);
                        if (cmp != 0) return cmp;
                        return a.Uid.CompareTo(b.Uid);
                    });

                    var modes = new[] { 2, 1 };
                    var modeStats = new List<CompareModeStats>(modes.Length);
                    Console.WriteLine($"=== NpcQuickBench PATH_COMPARE ({mapArg}, map={mapPath}) ===");
                    Console.WriteLine($"Config: warmup={warmupTicks}, iters={measureTicks}, dt={dt:F2}s, seed={DefaultSeed}, NPC_PARALLEL={threadParallel}, ParallelProcessCount={parallelCount}");
                    Console.WriteLine($"Anchors: total={anchors.Coords.Count}, warps={anchors.WarpAnchors}, floorSamples={anchors.FloorAnchors}; spawns={spawned.Count}, A* pairs={aStarPairs.Count}, BFS sources={bfsSources.Count}");
                    Console.WriteLine();

                    void SubmitPathBurst(int tick, List<Task<PathResultEvent>> pending)
                    {
                        for (var i = 0; i < DefaultAStarPerTick; i++)
                        {
                            var p = aStarPairs[(tick * DefaultAStarPerTick + i) % aStarPairs.Count];
                            var task = pathSys.GetPath(
                                p.Start, p.End, 0.5f, pathCollision.Layer, pathCollision.Mask,
                                CancellationToken.None, pathFlags);
                            pending.Add(task);
                        }
                        if (bfsSources.Count > 0)
                        {
                            for (var i = 0; i < DefaultBfsPerTick; i++)
                            {
                                var source = bfsSources[(tick * DefaultBfsPerTick + i) % bfsSources.Count];
                                var task = pathSys.GetRandomPath(source, 20f, CancellationToken.None, limit: 40, flags: pathFlags);
                                pending.Add(task);
                            }
                        }
                    }

                    foreach (var mode in modes)
                    {
                        pair.Server.CfgMan.SetCVar(PathfindingNativeCVars.PathNative, mode);
                        rng.SetSeed(DefaultSeed);
                        var stats = new CompareModeStats { Mode = mode };

                        // ---------------- Scenario A ----------------
                        var steerers = CreateSteerers(entMan, steeringSys, pathSys, anchors, spawned, Math.Min(DefaultSteadySteerers, spawned.Count));
                        var aPathUs = new double[measureTicks];
                        var aCombinedUs = new double[measureTicks];
                        var aPathAlloc = 0L;
                        var aCombinedAlloc = 0L;
                        long aCompleted = 0, aOk = 0, aNo = 0;

                        void StepA(int sampleIdx)
                        {
                            timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                            RepairSteerers(entMan, steeringSys, steerers, timing.CurTime);
                            var b0 = GC.GetAllocatedBytesForCurrentThread();
                            var t0 = Stopwatch.GetTimestamp();
                            npcSys.Update(dt);
                            var npcUs = TicksToUs(Stopwatch.GetTimestamp() - t0);
                            var npcAlloc = Math.Max(0, GC.GetAllocatedBytesForCurrentThread() - b0);

                            b0 = GC.GetAllocatedBytesForCurrentThread();
                            t0 = Stopwatch.GetTimestamp();
                            steeringSys.Update(dt);
                            var steerUs = TicksToUs(Stopwatch.GetTimestamp() - t0);
                            var steerAlloc = Math.Max(0, GC.GetAllocatedBytesForCurrentThread() - b0);

                            var before = pathQueue.Snapshot();
                            b0 = GC.GetAllocatedBytesForCurrentThread();
                            t0 = Stopwatch.GetTimestamp();
                            pathSys.Update(dt);
                            var pathUs = TicksToUs(Stopwatch.GetTimestamp() - t0);
                            var pathAlloc = Math.Max(0, GC.GetAllocatedBytesForCurrentThread() - b0);
                            var (completed, _, doneOk, doneNo) = pathQueue.Diff(before);
                            if (sampleIdx >= 0)
                            {
                                aCompleted += completed;
                                aOk += doneOk;
                                aNo += doneNo;
                                aPathUs[sampleIdx] = pathUs;
                                aCombinedUs[sampleIdx] = npcUs + steerUs + pathUs;
                                aPathAlloc += pathAlloc;
                                aCombinedAlloc += npcAlloc + steerAlloc + pathAlloc;
                            }
                        }

                        for (var w = 0; w < warmupTicks; w++)
                            StepA(-1);
                        probe.ResetCounters();
                        aCompleted = 0; aOk = 0; aNo = 0; aPathAlloc = 0; aCombinedAlloc = 0;
                        for (var t = 0; t < measureTicks; t++)
                            StepA(t);
                        var aCounters = probe.Snapshot();
                        var aPathSort = (double[]) aPathUs.Clone();
                        Array.Sort(aPathSort);
                        var aPathMean = aPathSort.Length > 0 ? aPathSort.Average() : 0;
                        var aCompletedPerTick = measureTicks > 0 ? (double) aCompleted / measureTicks : 0;
                        stats.A = new CompareScenarioStats
                        {
                            MeanUs = aPathMean,
                            P50Us = Percentile(aPathSort, 0.50),
                            P95Us = Percentile(aPathSort, 0.95),
                            P99Us = Percentile(aPathSort, 0.99),
                            MaxUs = aPathSort.Length > 0 ? aPathSort[^1] : 0,
                            UsPerPath = aCompletedPerTick > 0 ? aPathMean / aCompletedPerTick : 0,
                            AllocBytesPerTick = measureTicks > 0 ? (double) aPathAlloc / measureTicks : 0,
                            Completed = aCompleted,
                            PathOk = aOk,
                            PathNo = aNo,
                            Counters = aCounters,
                        };

                        foreach (var steerer in steerers)
                        {
                            if (entMan.HasComponent<NPCSteeringComponent>(steerer.Uid))
                                steeringSys.Unregister(steerer.Uid);
                        }
                        for (var i = 0; i < 40 && pathQueue.Count > 0; i++)
                        {
                            timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                            pathSys.Update(dt);
                        }

                        // ---------------- Scenario C1 ----------------
                        var c1Us = new double[measureTicks];
                        long c1Alloc = 0;
                        var c1Pending = new List<Task<PathResultEvent>>();
                        int c1Completed = 0, c1PathOk = 0, c1PathNo = 0;
                        long c1Submitted = 0;

                        void StepC1(int sampleIdx, int tickIndex)
                        {
                            timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                            SubmitPathBurst(tickIndex, c1Pending);
                            if (sampleIdx >= 0)
                                c1Submitted += DefaultAStarPerTick + (bfsSources.Count == 0 ? 0 : DefaultBfsPerTick);
                            var b0 = GC.GetAllocatedBytesForCurrentThread();
                            var t0 = Stopwatch.GetTimestamp();
                            pathSys.Update(dt);
                            var us = TicksToUs(Stopwatch.GetTimestamp() - t0);
                            var alloc = Math.Max(0, GC.GetAllocatedBytesForCurrentThread() - b0);
                            CompletePendingPaths(c1Pending, ref c1Completed, ref c1PathOk, ref c1PathNo);
                            if (sampleIdx < 0)
                                return;
                            c1Us[sampleIdx] = us;
                            c1Alloc += alloc;
                        }

                        for (var w = 0; w < warmupTicks; w++)
                            StepC1(-1, w);
                        DrainWarmup(pathSys, timing, dt, c1Pending);
                        c1Completed = 0; c1PathOk = 0; c1PathNo = 0; c1Submitted = 0; c1Alloc = 0;
                        probe.ResetCounters();
                        for (var t = 0; t < measureTicks; t++)
                            StepC1(t, warmupTicks + t);
                        var c1Counters = probe.Snapshot();
                        var c1Sort = (double[]) c1Us.Clone();
                        Array.Sort(c1Sort);
                        var c1Mean = c1Sort.Length > 0 ? c1Sort.Average() : 0;
                        var c1CompletionsPerTick = measureTicks > 0 ? (double) c1Completed / measureTicks : 0;
                        stats.C1 = new CompareScenarioStats
                        {
                            MeanUs = c1Mean,
                            P50Us = Percentile(c1Sort, 0.50),
                            P95Us = Percentile(c1Sort, 0.95),
                            P99Us = Percentile(c1Sort, 0.99),
                            MaxUs = c1Sort.Length > 0 ? c1Sort[^1] : 0,
                            UsPerPath = c1CompletionsPerTick > 0 ? c1Mean / c1CompletionsPerTick : 0,
                            AllocBytesPerTick = measureTicks > 0 ? (double) c1Alloc / measureTicks : 0,
                            Submitted = c1Submitted,
                            Completed = c1Completed,
                            PathOk = c1PathOk,
                            PathNo = c1PathNo,
                            Counters = c1Counters,
                        };

                        for (var i = 0; i < 500 && (c1Pending.Count > 0 || pathQueue.Count > 0); i++)
                        {
                            timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                            pathSys.Update(dt);
                            CompletePendingPaths(c1Pending, ref c1Completed, ref c1PathOk, ref c1PathNo);
                        }

                        // ---------------- Scenario C2 ----------------
                        var doors = new List<(EntityUid Uid, PhysicsComponent Phys, bool InitialCollide)>();
                        var usedChunks = new HashSet<Vector2i>();
                        foreach (var entry in doorEntries)
                        {
                            if (doors.Count >= 12)
                                break;
                            if (!usedChunks.Add(entry.Chunk))
                                continue;
                            doors.Add((entry.Uid, entry.Phys, entry.InitialCollide));
                        }

                        if (mode == 2)
                        {
                            var grid = new Entity<MapGridComponent>(mainGrid, gridComp);
                            var proc = Process.GetCurrentProcess();
                            foreach (var n in new[] { 1, 12 })
                            {
                                if (doors.Count < n)
                                    throw new InvalidOperationException("Insufficient doors");
                                for (var phase = 0; phase < 2; phase++)
                                {
                                    for (var i = 0; i < n; i++)
                                    {
                                        var (uid, body, _) = doors[i];
                                        physicsSys.SetCanCollide(uid, !body.CanCollide, body: body);
                                    }
                                    pathSys.ProbeDue(gridPath1);
                                    updateGrid(parallelOptions);
                                    pathSys.VerifyGrid(grid, gridPath1, $"{mapArg}-{n}-{phase}");
                                }

                                const int rounds = 80;
                                for (var r = -3; r < 12; r++)
                                {
                                    for (var b = 0; b < 2; b++)
                                    {
                                        pathSys.ProbeOld = ((b + r) & 1) == 0;
                                        var samples = new double[rounds];
                                        var dirty = 0;
                                        long alloc = 0;
                                        var cpu0 = proc.TotalProcessorTime;
                                        for (var j = 0; j < rounds; j++)
                                        {
                                            timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                                            for (var i = 0; i < n; i++)
                                            {
                                                var (id, body, _) = doors[i];
                                                physicsSys.SetCanCollide(id, !body.CanCollide, body: body);
                                            }
                                            if (gridPath1.DirtyChunks.Count == 0)
                                                throw new InvalidOperationException("No dirty chunks");
                                            dirty += gridPath1.DirtyChunks.Count;
                                            pathSys.ProbeDue(gridPath1);
                                            var alloc0 = GC.GetAllocatedBytesForCurrentThread();
                                            var time = Stopwatch.GetTimestamp();
                                            updateGrid(parallelOptions);
                                            samples[j] = TicksToUs(Stopwatch.GetTimestamp() - time);
                                            alloc += GC.GetAllocatedBytesForCurrentThread() - alloc0;
                                            if (gridPath1.DirtyChunks.Count > 0)
                                                throw new InvalidOperationException("Failed to process chunks");
                                        }
                                        var cpuUs = (proc.TotalProcessorTime - cpu0).TotalMicroseconds / rounds;
                                        Array.Sort(samples);
                                        if (r >= 0)
                                            Console.WriteLine($"GridProbe map={mapArg} cpus={Environment.ProcessorCount} doors={n} round={r} old={pathSys.ProbeOld} chunks={dirty} mean={samples.Average():F2} median={samples[rounds/2]:F2} p95={samples[rounds*95/100-1]:F2} cpuUs={cpuUs:F2} bytes={alloc / rounds}");
                                    }
                                }
                                pathSys.ProbeOld = false;
                            }
                        }

                        var c2TotalUs = new double[measureTicks];
                        var c2GridUsList = new List<double>();
                        long c2Alloc = 0;
                        long c2GridAlloc = 0;
                        var c2Pending = new List<Task<PathResultEvent>>();
                        int c2Completed = 0, c2PathOk = 0, c2PathNo = 0;
                        long c2Submitted = 0;
                        const int churnCadence = 10;

                        void StepC2(int sampleIdx, int tickIndex)
                        {
                            timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                            if (tickIndex % churnCadence == 0 && doors.Count > 0)
                            {
                                foreach (var (uid, phys, _) in doors)
                                    physicsSys.SetCanCollide(uid, !phys.CanCollide, body: phys);
                            }

                            SubmitPathBurst(tickIndex, c2Pending);
                            if (sampleIdx >= 0)
                                c2Submitted += DefaultAStarPerTick + (bfsSources.Count == 0 ? 0 : DefaultBfsPerTick);

                            var dirtyBefore = gridPath1.DirtyChunks.Count;
                            var gridDue = timing.CurTime >= gridPath1.NextUpdate && !pathSys.PauseUpdating;
                            var willRunGrid = dirtyBefore > 0 && gridDue;

                            double gridUs = 0;
                            long gridAlloc = 0;
                            if (willRunGrid)
                            {
                                var gb0 = GC.GetAllocatedBytesForCurrentThread();
                                var gt0 = Stopwatch.GetTimestamp();
                                updateGrid(parallelOptions);
                                gridUs = TicksToUs(Stopwatch.GetTimestamp() - gt0);
                                gridAlloc = Math.Max(0, GC.GetAllocatedBytesForCurrentThread() - gb0);
                            }

                            var b0 = GC.GetAllocatedBytesForCurrentThread();
                            var t0 = Stopwatch.GetTimestamp();
                            pathSys.Update(dt);
                            var updateUs = TicksToUs(Stopwatch.GetTimestamp() - t0);
                            var updateAlloc = Math.Max(0, GC.GetAllocatedBytesForCurrentThread() - b0);
                            CompletePendingPaths(c2Pending, ref c2Completed, ref c2PathOk, ref c2PathNo);

                            if (sampleIdx < 0)
                                return;
                            c2TotalUs[sampleIdx] = gridUs + updateUs;
                            c2Alloc += gridAlloc + updateAlloc;
                            if (willRunGrid)
                            {
                                c2GridUsList.Add(gridUs);
                                c2GridAlloc += gridAlloc;
                            }
                        }

                        for (var w = 0; w < warmupTicks; w++)
                            StepC2(-1, w);
                        DrainWarmup(pathSys, timing, dt, c2Pending);
                        c2Completed = 0; c2PathOk = 0; c2PathNo = 0; c2Submitted = 0; c2Alloc = 0; c2GridAlloc = 0; c2GridUsList.Clear();
                        probe.ResetCounters();
                        for (var t = 0; t < measureTicks; t++)
                            StepC2(t, warmupTicks + t);
                        var c2Counters = probe.Snapshot();

                        foreach (var (uid, phys, initialCollide) in doors)
                            physicsSys.SetCanCollide(uid, initialCollide, body: phys);

                        var c2Sort = (double[]) c2TotalUs.Clone();
                        Array.Sort(c2Sort);
                        var c2Mean = c2Sort.Length > 0 ? c2Sort.Average() : 0;
                        var c2GridArr = c2GridUsList.ToArray();
                        var c2CompletionsPerTick = measureTicks > 0 ? (double) c2Completed / measureTicks : 0;
                        stats.C2 = new CompareScenarioStats
                        {
                            MeanUs = c2Mean,
                            P50Us = Percentile(c2Sort, 0.50),
                            P95Us = Percentile(c2Sort, 0.95),
                            P99Us = Percentile(c2Sort, 0.99),
                            MaxUs = c2Sort.Length > 0 ? c2Sort[^1] : 0,
                            UsPerPath = c2CompletionsPerTick > 0 ? c2Mean / c2CompletionsPerTick : 0,
                            AllocBytesPerTick = measureTicks > 0 ? (double) c2Alloc / measureTicks : 0,
                            GridAvgUs = c2GridArr.Length > 0 ? c2GridArr.Average() : 0,
                            GridMaxUs = c2GridArr.Length > 0 ? c2GridArr.Max() : 0,
                            GridAllocBytes = c2GridArr.Length > 0 ? (double) c2GridAlloc / c2GridArr.Length : 0,
                            Submitted = c2Submitted,
                            Completed = c2Completed,
                            PathOk = c2PathOk,
                            PathNo = c2PathNo,
                            Counters = c2Counters,
                        };

                        for (var i = 0; i < 200 && (c2Pending.Count > 0 || pathQueue.Count > 0); i++)
                        {
                            timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                            pathSys.Update(dt);
                            CompletePendingPaths(c2Pending, ref c2Completed, ref c2PathOk, ref c2PathNo);
                        }

                        stats.AggregateCounters = new NativeCounters(
                            stats.A.Counters.NativeAStarRuns + stats.C1.Counters.NativeAStarRuns + stats.C2.Counters.NativeAStarRuns,
                            stats.A.Counters.NativeBfsRuns + stats.C1.Counters.NativeBfsRuns + stats.C2.Counters.NativeBfsRuns,
                            stats.A.Counters.CSharpSoAAStarRuns + stats.C1.Counters.CSharpSoAAStarRuns + stats.C2.Counters.CSharpSoAAStarRuns,
                            stats.A.Counters.CSharpSoABfsRuns + stats.C1.Counters.CSharpSoABfsRuns + stats.C2.Counters.CSharpSoABfsRuns,
                            stats.A.Counters.ShadowChecks + stats.C1.Counters.ShadowChecks + stats.C2.Counters.ShadowChecks,
                            stats.A.Counters.ShadowMismatches + stats.C1.Counters.ShadowMismatches + stats.C2.Counters.ShadowMismatches,
                            Math.Max(stats.A.Counters.ShadowMaxCostDiff, Math.Max(stats.C1.Counters.ShadowMaxCostDiff, stats.C2.Counters.ShadowMaxCostDiff)),
                            stats.A.Counters.Fallbacks + stats.C1.Counters.Fallbacks + stats.C2.Counters.Fallbacks);
                        modeStats.Add(stats);
                    }

                    pair.Server.CfgMan.SetCVar(PathfindingNativeCVars.PathNative, 0);

                    foreach (var stats in modeStats)
                    {
                        Console.WriteLine($"--- Mode {stats.Mode} {ModeLabel(stats.Mode)} ---");
                        Console.WriteLine($"{"Scenario",-10} | {"mean us",9} | {"p50 us",9} | {"p95 us",9} | {"p99 us",9} | {"max us",9} | {"us/path",8} | {"alloc B/t",10} | {"path/noPath",15} | {"grid avg/max/alloc",24}");
                        Console.WriteLine(new string('-', 134));
                        PrintCompareRow("A", stats.A);
                        PrintCompareRow("C1", stats.C1);
                        PrintCompareRow("C2", stats.C2);
                        Console.WriteLine($"Unfinished queries at sample end: C1={stats.C1.Submitted - stats.C1.Completed}, C2={stats.C2.Submitted - stats.C2.Completed}");
                        var c = stats.AggregateCounters;
                        if (stats.Mode == 1)
                        {
                            Console.WriteLine($"Shadow parity: checks={c.ShadowChecks} mismatches={c.ShadowMismatches} maxCostDiff={c.ShadowMaxCostDiff:G9} fallbacks={c.Fallbacks}");
                        }
                        else if (stats.Mode == 2)
                        {
                            Console.WriteLine($"Native runs: A*={c.NativeAStarRuns} BFS={c.NativeBfsRuns} fallbacks={c.Fallbacks}");
                        }
                        else if (stats.Mode == 3)
                        {
                            Console.WriteLine($"C# SoA runs: A*={c.CSharpSoAAStarRuns} BFS={c.CSharpSoABfsRuns} fallbacks={c.Fallbacks}");
                        }
                        if (stats.Mode == 1 && (c.ShadowChecks == 0 || c.ShadowMismatches != 0) ||
                            stats.Mode == 2 && (c.NativeAStarRuns == 0 || c.NativeBfsRuns == 0) ||
                            stats.Mode == 3 && (c.CSharpSoAAStarRuns == 0 || c.CSharpSoABfsRuns == 0))
                            throw new InvalidOperationException($"Path mode {stats.Mode} failed activity or parity checks.");

                        Console.WriteLine();
                    }
                    _ = steeringAccess;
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

    private static string ModeLabel(int mode) => mode switch
    {
        0 => "(C# baseline)",
        1 => "(Blood shadow)",
        2 => "(Blood native cutover)",
        3 => "(C# SoA control)",
        _ => string.Empty,
    };

    private static void PrintCompareRow(string scenario, CompareScenarioStats s)
    {
        var grid = s.GridAvgUs > 0 || s.GridMaxUs > 0 || s.GridAllocBytes > 0
            ? $"{s.GridAvgUs,7:F1}/{s.GridMaxUs,7:F1}/{s.GridAllocBytes,7:F0}"
            : "n/a";
        Console.WriteLine($"{scenario,-10} | {s.MeanUs,9:F1} | {s.P50Us,9:F1} | {s.P95Us,9:F1} | {s.P99Us,9:F1} | {s.MaxUs,9:F1} | {s.UsPerPath,8:F1} | {s.AllocBytesPerTick,10:F0} | {s.PathOk,7}/{s.PathNo,-7} | {grid,24}");
    }

    public static async Task RunAsync(string mapArg)
    {
        if (Environment.GetEnvironmentVariable("PATH_COMPARE") == "1")
        {
            await RunPathCompareAsync(mapArg);
            return;
        }

#if !DEBUG
        ProgramShared.PathOffset = "";
#endif
        var mapPath = ResolveMapPath(mapArg);
        var warmupTicks = GetEnvInt("NPC_WARMUP", DefaultWarmupTicks);
        var measureTicks = GetEnvInt("NPC_ITERS", DefaultMeasureTicks);
        var threadParallel = GetEnvNonNegInt("NPC_PARALLEL", 0);
        var dt = DefaultDt;

        PoolManager.Startup();
        try
        {
            var logOut = Environment.GetEnvironmentVariable("NPC_DEBUG") != null ? Console.Out : StreamWriter.Null;
            var pair = await PoolManager.GetServerClient(
                new PoolSettings { Connected = true, Dirty = true },
                testContext: new ExternalTestContext($"NpcQuickBench_{mapArg}", logOut));
            try
            {
                var entMan = pair.Server.ResolveDependency<IEntityManager>();
                var timing = pair.Server.ResolveDependency<IGameTiming>();
                pair.Server.CfgMan.SetCVar(CVars.NetPVS, true);
                pair.Server.CfgMan.SetCVar(CVars.NetTickrate, 20);
                pair.Server.CfgMan.SetCVar(CVars.ThreadParallelCount, threadParallel);
                pair.Server.CfgMan.SetCVar(GoobCVars.DisablePathfinding, false);
                pair.Server.CfgMan.SetCVar(CCVars.NPCMaxUpdates, DefaultProdNpcMaxUpdates);
                pair.Server.ResolveDependency<IRobustRandom>().SetSeed(DefaultSeed);

                EntityUid mainGrid = default;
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
                });

                var anchors = new AnchorSet();
                for (var attempt = 0; attempt < 4; attempt++)
                {
                    await pair.Server.WaitRunTicks(attempt == 0 ? 20 : 10);
                    await pair.Server.WaitPost(() =>
                    {
                        var pathSys = entMan.System<PathfindingSystem>();
                        var mapSys = entMan.System<SharedMapSystem>();
                        var collected = BuildAnchors(entMan, mainGrid, pathSys, mapSys);
                        if (collected.Coords.Count >= anchors.Coords.Count)
                            anchors = collected;
                    });

                    if (anchors.Coords.Count >= 250)
                        break;
                }

                if (anchors.Coords.Count == 0)
                    throw new Exception($"Could not discover any valid walkable anchors on {mapPath} (warps={anchors.WarpsSeen}, tiles={anchors.TilesSeen}, polyHits={anchors.PolyHits}, free={anchors.FreePolyHits}, gridChunks={anchors.GridChunks})");

                var npcMaxUpdates = pair.Server.CfgMan.GetCVar(CCVars.NPCMaxUpdates);
                var parallelCount = pair.Server.ResolveDependency<IParallelManager>().ParallelProcessCount;

                await pair.Server.WaitPost(() =>
                {
                    var npcSys = entMan.System<NPCSystem>();
                    var steeringSys = entMan.System<NPCSteeringSystem>();
                    var pathSys = entMan.System<PathfindingSystem>();
                    var mapSys = entMan.System<SharedMapSystem>();
                    var physicsSys = entMan.System<SharedPhysicsSystem>();
                    var steeringAccess = new SteeringAccess();
                    var pathQueue = new PathQueueMonitor(pathSys);

                    var nativeActive = entMan.Count<ActiveNPCComponent>();
                    var nativeHtn = entMan.Count<HTNComponent>();
                    var targetTotal = Math.Max(nativeActive, DefaultActiveNpcTarget);
                    var toSpawn = Math.Max(0, targetTotal - nativeActive);
                    var spawned = new List<EntityUid>(toSpawn);
                    var idleRoot = new HTNCompoundTask { Task = "IdleSpinCompound" };

                    for (var i = 0; i < toSpawn; i++)
                    {
                        var coord = anchors.Coords[i % anchors.Coords.Count];
                        var uid = entMan.SpawnAttachedTo("MobCockroach", coord);
                        if (!entMan.TryGetComponent<HTNComponent>(uid, out var htn))
                            throw new Exception($"Spawned MobCockroach {uid} has no HTNComponent");

                        // Keep the 250 steady-state HTN NPCs in real idle planning/operator work
                        // without letting un-simulated movement registration add hundreds of steerers.
                        htn.RootTask = idleRoot;
                        if (!entMan.HasComponent<ActiveNPCComponent>(uid))
                            npcSys.WakeNPC(uid, htn);
                        EnableNavFlags(entMan, uid);
                        spawned.Add(uid);
                    }

                    // Normalize map-native active HTN mobs into the same non-moving steady-state idle
                    // workload so only the explicitly registered steerers drive steering.
                    var htnSys = entMan.System<HTNSystem>();
                    var activeHtns = new List<(EntityUid Uid, HTNComponent Comp)>();
                    var activeQuery = entMan.EntityQueryEnumerator<ActiveNPCComponent, HTNComponent>();
                    while (activeQuery.MoveNext(out var uid, out _, out var htn))
                        activeHtns.Add((uid, htn));

                    foreach (var (uid, htn) in activeHtns)
                    {
                        if (htn.Enabled)
                        {
                            if (htn.RootTask.Task != "IdleSpinCompound" || htn.Plan != null || htn.PlanningJob != null)
                            {
                                var ent = new Entity<HTNComponent>(uid, htn);
                                htnSys.SetHTNEnabled(ent, false);
                                htn.RootTask = idleRoot;
                                htnSys.SetHTNEnabled(ent, true);
                            }
                        }

                        EnableNavFlags(entMan, uid);
                    }

                    var leftoverSteerers = new List<EntityUid>();
                    var leftoverQuery = entMan.EntityQueryEnumerator<NPCSteeringComponent>();
                    while (leftoverQuery.MoveNext(out var uid, out _))
                        leftoverSteerers.Add(uid);
                    foreach (var uid in leftoverSteerers)
                        steeringSys.Unregister(uid);

                    var totalActive = entMan.Count<ActiveNPCComponent>();
                    var totalHtn = entMan.Count<HTNComponent>();

                    Console.WriteLine($"=== NpcQuickBench ({mapArg}, map={mapPath}) ===");
                    Console.WriteLine($"Config: warmup={warmupTicks}, iters={measureTicks}, dt={dt:F2}s, seed={DefaultSeed}, NPC_PARALLEL={threadParallel}, ParallelProcessCount={parallelCount}, npc.max_updates={npcMaxUpdates}");
                    Console.WriteLine($"Anchors: total={anchors.Coords.Count}, warps={anchors.WarpAnchors}, floorSamples={anchors.FloorAnchors}");
                    Console.WriteLine($"Spawn: nativeActive={nativeActive}, nativeHtn={nativeHtn}, spawned={spawned.Count}, activeNPCs={totalActive}, htnNPCs={totalHtn}");
                    Console.WriteLine();

                    // ------------------------------------------------------------
                    // Scenario A: prod-like steady state (~250 active HTN, ~15 steering)
                    // ------------------------------------------------------------
                    var aSteerers = CreateSteerers(entMan, steeringSys, pathSys, anchors, spawned, Math.Min(DefaultSteadySteerers, spawned.Count));
                    var aNpcUs = new double[measureTicks];
                    var aSteerUs = new double[measureTicks];
                    var aPathUs = new double[measureTicks];
                    var aCombinedUs = new double[measureTicks];
                    long aNpcAlloc = 0;
                    long aSteerAlloc = 0;
                    long aPathAlloc = 0;
                    long aCombinedAlloc = 0;
                    var aActiveMin = int.MaxValue;
                    var aActiveMax = 0;
                    var aActiveSum = 0;
                    long aPathCompleted = 0;
                    long aPathSubmitted = 0;
                    long aPathOk = 0;
                    long aPathNo = 0;
                    var aGridTicks = 0;
                    var aMainGridPath = entMan.GetComponent<GridPathfindingComponent>(mainGrid);

                    void StepScenarioA(int sampleIdx)
                    {
                        timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                        RepairSteerers(entMan, steeringSys, aSteerers, timing.CurTime);
                        var queueBeforeTick = pathQueue.Count;

                        var b0 = GC.GetAllocatedBytesForCurrentThread();
                        var t0 = Stopwatch.GetTimestamp();
                        npcSys.Update(dt);
                        var npcUs = TicksToUs(Stopwatch.GetTimestamp() - t0);
                        var npcAlloc = Math.Max(0, GC.GetAllocatedBytesForCurrentThread() - b0);

                        b0 = GC.GetAllocatedBytesForCurrentThread();
                        t0 = Stopwatch.GetTimestamp();
                        steeringSys.Update(dt);
                        var steerUs = TicksToUs(Stopwatch.GetTimestamp() - t0);
                        var steerAlloc = Math.Max(0, GC.GetAllocatedBytesForCurrentThread() - b0);

                        var active = steeringAccess.GetActiveCount(steeringSys);
                        var before = pathQueue.Snapshot();
                        var queuedBeforePath = pathQueue.Count;
                        var aWillGrid = aMainGridPath.DirtyChunks.Count > 0 && timing.CurTime >= aMainGridPath.NextUpdate && !pathSys.PauseUpdating;
                        b0 = GC.GetAllocatedBytesForCurrentThread();
                        t0 = Stopwatch.GetTimestamp();
                        pathSys.Update(dt);
                        var pathUs = TicksToUs(Stopwatch.GetTimestamp() - t0);
                        var pathAlloc = Math.Max(0, GC.GetAllocatedBytesForCurrentThread() - b0);
                        if (aWillGrid && sampleIdx >= 0)
                            aGridTicks++;
                        var (completed, _, doneOk, doneNo) = pathQueue.Diff(before);
                        var added = Math.Max(0, queuedBeforePath - queueBeforeTick);
                        if (sampleIdx >= 0)
                        {
                            aPathCompleted += completed;
                            aPathSubmitted += added;
                            aPathOk += doneOk;
                            aPathNo += doneNo;
                        }

                        if (sampleIdx < 0)
                            return;

                        aNpcUs[sampleIdx] = npcUs;
                        aSteerUs[sampleIdx] = steerUs;
                        aPathUs[sampleIdx] = pathUs;
                        aCombinedUs[sampleIdx] = npcUs + steerUs + pathUs;
                        aNpcAlloc += npcAlloc;
                        aSteerAlloc += steerAlloc;
                        aPathAlloc += pathAlloc;
                        aCombinedAlloc += npcAlloc + steerAlloc + pathAlloc;
                        aActiveMin = Math.Min(aActiveMin, active);
                        aActiveMax = Math.Max(aActiveMax, active);
                        aActiveSum += active;
                    }

                    for (var w = 0; w < warmupTicks; w++)
                        StepScenarioA(-1);
                    for (var t = 0; t < measureTicks; t++)
                        StepScenarioA(t);

                    var aActiveAvg = measureTicks > 0 ? (double) aActiveSum / measureTicks : 0;
                    Console.WriteLine("--- Scenario A: Prod-like Steady (~250 active HTN, ~15 steering) ---");
                    Console.WriteLine($"Counts: ActiveNPCComponent={entMan.Count<ActiveNPCComponent>()}, HTNComponent={entMan.Count<HTNComponent>()}, registeredSteerers={aSteerers.Count}, steeringComponents={entMan.Count<NPCSteeringComponent>()}");
                    Console.WriteLine($"Active steerers: min={aActiveMin}, avg={aActiveAvg:F1}, max={aActiveMax}, final={steeringAccess.GetActiveCount(steeringSys)}");
                    Console.WriteLine($"Pathfinding: pending={pathQueue.Count}, completedDuringMeasure={aPathCompleted} (path={aPathOk}, noPath={aPathNo}), addedDuringMeasure={aPathSubmitted}, gridTicksDuringMeasure={aGridTicks}");
                    PrintStatsHeader();
                    PrintStatsRow("NPCSystem.Update", aNpcUs, aNpcAlloc, measureTicks);
                    PrintStatsRow("NPCSteeringSystem.Update", aSteerUs, aSteerAlloc, measureTicks);
                    PrintStatsRow("PathfindingSystem.Update", aPathUs, aPathAlloc, measureTicks);
                    PrintStatsRow("COMBINED (NPC triad)", aCombinedUs, aCombinedAlloc, measureTicks);
                    Console.WriteLine();

                    // Tear down A steerers cleanly.
                    foreach (var steerer in aSteerers)
                    {
                        if (entMan.HasComponent<NPCSteeringComponent>(steerer.Uid))
                            steeringSys.Unregister(steerer.Uid);
                    }

                    for (var i = 0; i < 20 && pathQueue.Count > 0; i++)
                    {
                        timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                        pathSys.Update(dt);
                    }

                    // ------------------------------------------------------------
                    // Scenario B: steering stress (80 active steerers)
                    // ------------------------------------------------------------
                    var bSteerers = CreateSteerers(entMan, steeringSys, pathSys, anchors, spawned, Math.Min(DefaultStressSteerers, spawned.Count));
                    var bUs = new double[measureTicks];
                    long bAlloc = 0;
                    var bActiveMin = int.MaxValue;
                    var bActiveMax = 0;
                    var bActiveSum = 0;

                    void StepScenarioB(int sampleIdx)
                    {
                        timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                        RepairSteerers(entMan, steeringSys, bSteerers, timing.CurTime);

                        var b0 = GC.GetAllocatedBytesForCurrentThread();
                        var t0 = Stopwatch.GetTimestamp();
                        steeringSys.Update(dt);
                        var us = TicksToUs(Stopwatch.GetTimestamp() - t0);
                        var alloc = Math.Max(0, GC.GetAllocatedBytesForCurrentThread() - b0);

                        // Service pathfinding outside the timed steering call so steerers keep paths.
                        pathSys.Update(dt);

                        var active = steeringAccess.GetActiveCount(steeringSys);
                        if (sampleIdx < 0)
                            return;

                        bUs[sampleIdx] = us;
                        bAlloc += alloc;
                        bActiveMin = Math.Min(bActiveMin, active);
                        bActiveMax = Math.Max(bActiveMax, active);
                        bActiveSum += active;
                    }

                    for (var w = 0; w < warmupTicks; w++)
                        StepScenarioB(-1);
                    for (var t = 0; t < measureTicks; t++)
                        StepScenarioB(t);

                    var bActiveAvg = measureTicks > 0 ? (double) bActiveSum / measureTicks : 0;
                    Summarize(bUs, out var bMean, out _, out _, out _, out _);
                    Console.WriteLine("--- Scenario B: Steering Stress (80 active steerers) ---");
                    Console.WriteLine($"Counts: registeredSteerers={bSteerers.Count}, steeringComponents={entMan.Count<NPCSteeringComponent>()}");
                    Console.WriteLine($"Active steerers: min={bActiveMin}, avg={bActiveAvg:F1}, max={bActiveMax}, final={steeringAccess.GetActiveCount(steeringSys)}");
                    PrintStatsHeader();
                    PrintStatsRow("NPCSteeringSystem.Update", bUs, bAlloc, measureTicks);
                    Console.WriteLine($"Derived: mean={bMean:F1} us/tick, activeSteerersAvg={bActiveAvg:F1}, us/steerer={(bActiveAvg > 0 ? bMean / bActiveAvg : 0):F1}");
                    Console.WriteLine();

                    foreach (var steerer in bSteerers)
                    {
                        if (entMan.HasComponent<NPCSteeringComponent>(steerer.Uid))
                            steeringSys.Unregister(steerer.Uid);
                    }

                    for (var i = 0; i < 40 && pathQueue.Count > 0; i++)
                    {
                        timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                        pathSys.Update(dt);
                    }

                    // ------------------------------------------------------------
                    // Shared pathfinding burst setup for C1 and C2
                    // ------------------------------------------------------------
                    var pathFlags = PathfindingRequestFlags;
                    var pathPairCount = Math.Min(32, Math.Max(1, anchors.Coords.Count));
                    var aStarPairs = new List<(EntityCoordinates Start, EntityCoordinates End, float Dist)>(pathPairCount);
                    for (var i = 0; i < pathPairCount; i++)
                    {
                        var startIdx = (int) ((long) i * anchors.Coords.Count / pathPairCount);
                        var far = FindFarAnchors(anchors, startIdx, 1);
                        var endIdx = far.Length > 0 ? far[0] : (startIdx + 1) % anchors.Coords.Count;
                        var dist = Vector2.Distance(anchors.Positions[startIdx], anchors.Positions[endIdx]);
                        aStarPairs.Add((anchors.Coords[startIdx], anchors.Coords[endIdx], dist));
                    }

                    var bfsSources = new List<EntityUid>();
                    for (var i = 0; i < DefaultBfsPerTick && spawned.Count > 0; i++)
                    {
                        var idx = (int) ((long) i * spawned.Count / DefaultBfsPerTick);
                        bfsSources.Add(spawned[idx % spawned.Count]);
                    }

                    var pathCollision = physicsSys.GetHardCollision(spawned.Count > 0 ? spawned[0] : EntityUid.Invalid);

                    void SubmitPathBurst(int tick, List<Task<PathResultEvent>> pending)
                    {
                        for (var i = 0; i < DefaultAStarPerTick; i++)
                        {
                            var pair = aStarPairs[(tick * DefaultAStarPerTick + i) % aStarPairs.Count];
                            var task = pathSys.GetPath(
                                pair.Start,
                                pair.End,
                                0.5f,
                                pathCollision.Layer,
                                pathCollision.Mask,
                                CancellationToken.None,
                                pathFlags);
                            pending.Add(task);
                        }

                        if (bfsSources.Count > 0)
                        {
                            for (var i = 0; i < DefaultBfsPerTick; i++)
                            {
                                var source = bfsSources[(tick * DefaultBfsPerTick + i) % bfsSources.Count];
                                var task = pathSys.GetRandomPath(
                                    source,
                                    20f,
                                    CancellationToken.None,
                                    limit: 40,
                                    flags: pathFlags);
                                pending.Add(task);
                            }
                        }
                    }

                    // ------------------------------------------------------------
                    // Scenario C1: A*/BFS burst on a steady grid
                    // ------------------------------------------------------------
                    var c1Us = new double[measureTicks];
                    long c1Alloc = 0;
                    var c1Pending = new List<Task<PathResultEvent>>();
                    int c1Completed = 0, c1PathOk = 0, c1PathNo = 0;
                    long c1Submitted = 0;

                    void StepScenarioC1(int sampleIdx, int tickIndex)
                    {
                        timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                        SubmitPathBurst(tickIndex, c1Pending);
                        if (sampleIdx >= 0)
                            c1Submitted += DefaultAStarPerTick + (bfsSources.Count == 0 ? 0 : DefaultBfsPerTick);

                        var b0 = GC.GetAllocatedBytesForCurrentThread();
                        var t0 = Stopwatch.GetTimestamp();
                        pathSys.Update(dt);
                        var us = TicksToUs(Stopwatch.GetTimestamp() - t0);
                        var alloc = Math.Max(0, GC.GetAllocatedBytesForCurrentThread() - b0);

                        var compBefore = c1Completed;
                        CompletePendingPaths(c1Pending, ref c1Completed, ref c1PathOk, ref c1PathNo);

                        if (sampleIdx < 0)
                            return;

                        c1Us[sampleIdx] = us;
                        c1Alloc += alloc;
                    }

                    for (var w = 0; w < warmupTicks; w++)
                        StepScenarioC1(-1, w);
                    DrainWarmup(pathSys, timing, dt, c1Pending);
                    c1Completed = 0;
                    c1PathOk = 0;
                    c1PathNo = 0;
                    for (var t = 0; t < measureTicks; t++)
                        StepScenarioC1(t, warmupTicks + t);

                    Summarize(c1Us, out var c1Mean, out _, out _, out _, out _);
                    var c1CompletionsPerTick = measureTicks > 0 ? (double) c1Completed / measureTicks : 0;
                    var c1UsPerPath = c1Completed > 0 ? c1Mean / c1CompletionsPerTick : 0;
                    var pairDistMin = aStarPairs.Count > 0 ? aStarPairs.Min(x => x.Dist) : 0;
                    var pairDistAvg = aStarPairs.Count > 0 ? aStarPairs.Average(x => x.Dist) : 0;
                    var pairDistMax = aStarPairs.Count > 0 ? aStarPairs.Max(x => x.Dist) : 0;

                    Console.WriteLine("--- Scenario C1: A*/BFS Burst (steady grid) ---");
                    Console.WriteLine($"Requests: A*/tick={DefaultAStarPerTick}, BFS/tick={bfsSources.Count}, total/tick={DefaultAStarPerTick + bfsSources.Count}, pairs={aStarPairs.Count} (dist min/avg/max={pairDistMin:F1}/{pairDistAvg:F1}/{pairDistMax:F1} tiles), collisionLayer={pathCollision.Layer}, collisionMask={pathCollision.Mask}");
                    Console.WriteLine($"Paths: submittedDuringMeasure={c1Submitted}, completedDuringMeasure={c1Completed} ({c1CompletionsPerTick:F1}/tick), resultPath={c1PathOk}, resultNoPath={c1PathNo}, pendingEnd={c1Pending.Count}");
                    PrintStatsHeader();
                    PrintStatsRow("PathfindingSystem.Update", c1Us, c1Alloc, measureTicks);
                    Console.WriteLine($"Derived: mean={c1Mean:F1} us/tick, completions/tick={c1CompletionsPerTick:F1}, us/path={c1UsPerPath:F1}");
                    Console.WriteLine();

                    // Drain any continuing C1 jobs before C2.
                    for (var i = 0; i < 500 && (c1Pending.Count > 0 || pathQueue.Count > 0); i++)
                    {
                        timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                        pathSys.Update(dt);
                        CompletePendingPaths(c1Pending, ref c1Completed, ref c1PathOk, ref c1PathNo);
                    }

                    // ------------------------------------------------------------
                    // Scenario C2: grid/chunk churn via realistic door collision toggles
                    // ------------------------------------------------------------
                    var gridComp = entMan.GetComponent<MapGridComponent>(mainGrid);
                    var gridPath1 = entMan.GetComponent<GridPathfindingComponent>(mainGrid);
                    var doors = new List<(EntityUid Uid, PhysicsComponent Phys, bool InitialCollide)>();
                    var usedChunks = new HashSet<Vector2i>();
                    var doorEntries = new List<(EntityUid Uid, PhysicsComponent Phys, bool InitialCollide, Vector2i Chunk, Vector2i Tile)>();
                    var doorQuery = entMan.EntityQueryEnumerator<DoorComponent, PhysicsComponent, TransformComponent>();
                    while (doorQuery.MoveNext(out var uid, out _, out var phys, out var xf))
                    {
                        if (xf.GridUid != mainGrid || !phys.Initialized)
                            continue;

                        var tile = mapSys.TileIndicesFor(mainGrid, gridComp, xf.Coordinates);
                        // Avoid chunk borders so each toggled door dirties its own chunk.
                        if (tile.X % SharedPathfindingSystem.ChunkSize == 7 || tile.Y % SharedPathfindingSystem.ChunkSize == 7)
                            continue;

                        var chunk = new Vector2i(
                            (int) MathF.Floor(tile.X / (float) SharedPathfindingSystem.ChunkSize),
                            (int) MathF.Floor(tile.Y / (float) SharedPathfindingSystem.ChunkSize));
                        doorEntries.Add((uid, phys, phys.CanCollide, chunk, tile));
                    }

                    doorEntries.Sort((a, b) =>
                    {
                        var cmp = a.Chunk.X.CompareTo(b.Chunk.X);
                        if (cmp != 0) return cmp;
                        cmp = a.Chunk.Y.CompareTo(b.Chunk.Y);
                        if (cmp != 0) return cmp;
                        return a.Uid.CompareTo(b.Uid);
                    });

                    var doorTargetCount = 12;
                    foreach (var entry in doorEntries)
                    {
                        if (doors.Count >= doorTargetCount)
                            break;
                        if (!usedChunks.Add(entry.Chunk))
                            continue;
                        doors.Add((entry.Uid, entry.Phys, entry.InitialCollide));
                    }

                    var updateGridMethod = typeof(PathfindingSystem).GetMethod("UpdateGrid", BindingFlags.Instance | BindingFlags.NonPublic)
                                           ?? throw new InvalidOperationException("PathfindingSystem.UpdateGrid not found");
                    var updateGrid = (Action<ParallelOptions>) Delegate.CreateDelegate(typeof(Action<ParallelOptions>), pathSys, updateGridMethod);
                    var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = parallelCount };

                    var c2TotalUs = new double[measureTicks];
                    var c2GridUsList = new List<double>();
                    var c2GridTickTotalUs = new List<double>();
                    long c2Alloc = 0;
                    long c2GridAlloc = 0;
                    var c2Pending = new List<Task<PathResultEvent>>();
                    int c2Completed = 0, c2PathOk = 0, c2PathNo = 0;
                    long c2Submitted = 0;
                    var gridTicksDetected = 0;
                    var dirtyChunkMin = int.MaxValue;
                    var dirtyChunkMax = 0;
                    var dirtyChunkSum = 0;
                    var churnBursts = 0;
                    var churnCadence = 10; // 0.5s at 20 Hz (stable 0.45s cooldown cadence on tick grid)

                    void StepScenarioC2(int sampleIdx, int tickIndex)
                    {
                        timing.CurTick = new GameTick(timing.CurTick.Value + 1);

                        if (tickIndex % churnCadence == 0 && doors.Count > 0)
                        {
                            foreach (var (uid, phys, _) in doors)
                                physicsSys.SetCanCollide(uid, !phys.CanCollide, body: phys);

                            churnBursts++;
                            var dirty = gridPath1.DirtyChunks.Count;
                            dirtyChunkMin = Math.Min(dirtyChunkMin, dirty);
                            dirtyChunkMax = Math.Max(dirtyChunkMax, dirty);
                            dirtyChunkSum += dirty;
                        }

                        SubmitPathBurst(tickIndex, c2Pending);
                        if (sampleIdx >= 0)
                            c2Submitted += DefaultAStarPerTick + (bfsSources.Count == 0 ? 0 : DefaultBfsPerTick);

                        var dirtyBefore = gridPath1.DirtyChunks.Count;
                        var gridDue = timing.CurTime >= gridPath1.NextUpdate && !pathSys.PauseUpdating;
                        var willRunGrid = dirtyBefore > 0 && gridDue;

                        double gridUs = 0;
                        long gridAlloc = 0;
                        if (willRunGrid)
                        {
                            var gb0 = GC.GetAllocatedBytesForCurrentThread();
                            var gt0 = Stopwatch.GetTimestamp();
                            updateGrid(parallelOptions);
                            gridUs = TicksToUs(Stopwatch.GetTimestamp() - gt0);
                            gridAlloc = Math.Max(0, GC.GetAllocatedBytesForCurrentThread() - gb0);
                        }

                        var b0 = GC.GetAllocatedBytesForCurrentThread();
                        var t0 = Stopwatch.GetTimestamp();
                        pathSys.Update(dt);
                        var updateUs = TicksToUs(Stopwatch.GetTimestamp() - t0);
                        var updateAlloc = Math.Max(0, GC.GetAllocatedBytesForCurrentThread() - b0);

                        CompletePendingPaths(c2Pending, ref c2Completed, ref c2PathOk, ref c2PathNo);

                        if (willRunGrid)
                        {
                            gridTicksDetected++;
                            if (sampleIdx >= 0)
                            {
                                c2GridUsList.Add(gridUs);
                                c2GridTickTotalUs.Add(gridUs + updateUs);
                                c2GridAlloc += gridAlloc;
                            }
                        }

                        if (sampleIdx < 0)
                            return;

                        c2TotalUs[sampleIdx] = gridUs + updateUs;
                        c2Alloc += gridAlloc + updateAlloc;
                    }

                    for (var w = 0; w < warmupTicks; w++)
                        StepScenarioC2(-1, w);
                    DrainWarmup(pathSys, timing, dt, c2Pending);
                    c2Completed = 0;
                    c2PathOk = 0;
                    c2PathNo = 0;
                    churnBursts = 0;
                    dirtyChunkMin = int.MaxValue;
                    dirtyChunkMax = 0;
                    dirtyChunkSum = 0;
                    for (var t = 0; t < measureTicks; t++)
                        StepScenarioC2(t, warmupTicks + t);

                    // Restore doors to their initial collidable state.
                    foreach (var (uid, phys, initialCollide) in doors)
                        physicsSys.SetCanCollide(uid, initialCollide, body: phys);

                    Summarize(c2TotalUs, out var c2Mean, out _, out _, out _, out var c2Max);
                    var c2GridArr = c2GridUsList.ToArray();
                    var c2GridTickArr = c2GridTickTotalUs.ToArray();
                    var gridMean = c2GridArr.Length > 0 ? c2GridArr.Average() : 0;
                    var gridMax = c2GridArr.Length > 0 ? c2GridArr.Max() : 0;
                    var gridTickMean = c2GridTickArr.Length > 0 ? c2GridTickArr.Average() : 0;
                    var gridTickMax = c2GridTickArr.Length > 0 ? c2GridTickArr.Max() : 0;
                    var dirtyChunkAvg = churnBursts > 0 ? (double) dirtyChunkSum / churnBursts : 0;
                    var c2CompletionsPerTick = measureTicks > 0 ? (double) c2Completed / measureTicks : 0;

                    Console.WriteLine("--- Scenario C2: Pathfinding A*/BFS Burst + Grid/Door Churn ---");
                    Console.WriteLine($"Churn: doors={doors.Count}, bursts={churnBursts}, cadence={churnCadence} ticks ({churnCadence * dt:F2}s), dirtyChunksPerBurst min/avg/max={(dirtyChunkMin == int.MaxValue ? 0 : dirtyChunkMin)}/{dirtyChunkAvg:F1}/{(churnBursts > 0 ? dirtyChunkMax : 0)}");
                    Console.WriteLine($"Paths: submittedDuringMeasure={c2Submitted}, completedDuringMeasure={c2Completed} ({c2CompletionsPerTick:F1}/tick), resultPath={c2PathOk}, resultNoPath={c2PathNo}, pendingEnd={c2Pending.Count}");
                    Console.WriteLine($"UpdateGrid ticks detected: {gridTicksDetected} (of {warmupTicks + measureTicks}), measuredGridTicks={c2GridUsList.Count}, spikeTotalAvg={gridTickMean:F1} us, spikeTotalMax={gridTickMax:F1} us");
                    Console.WriteLine($"UpdateGrid isolated: avg={gridMean:F1} us, max={gridMax:F1} us, alloc={(c2GridUsList.Count > 0 ? (double) c2GridAlloc / c2GridUsList.Count : 0):F0} B/grid-tick");
                    PrintStatsHeader();
                    PrintStatsRow("PathfindingSystem.Update", c2TotalUs, c2Alloc, measureTicks);
                    if (c2GridArr.Length > 0)
                        PrintStatsRow("UpdateGrid isolated", c2GridArr, c2GridAlloc, c2GridArr.Length);
                    Console.WriteLine($"Derived: mean={c2Mean:F1} us/tick, max={c2Max:F1} us/tick, completions/tick={c2CompletionsPerTick:F1}");
                    Console.WriteLine();
                    _ = PathfindingRequestFlags;
                    _ = steeringAccess;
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
