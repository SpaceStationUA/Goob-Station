// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._Pirate.Native;
using Content.Shared.NPC;
using Robust.Shared.Map;

namespace Content.Server.NPC.Pathfinding;

public sealed partial class PathfindingSystem
{
    private const uint ExpectedPathCoreAbi = 1;
    private const uint ShadowBfsPickSeed = 0x9E3779B9u;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint PathCoreAbiVersionDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int PathCoreSolveDelegate(ref RawPathArgs args);

    private readonly object _nativeInitLock = new();
    private bool _nativeInitAttempted;
    private bool _nativeAvailable;
    private BloodRuntime.ReadTrap? _readTrap;
    private PathCoreSolveDelegate? _nativeSolveAStar;
    private PathCoreSolveDelegate? _nativeSolveBfs;
    private bool _nativeFailureLogged;

    private int _nativeMode;
    private long _nativeAStarRuns;
    private long _nativeBfsRuns;
    private long _csharpSoAAStarRuns;
    private long _csharpSoABfsRuns;
    private long _nativeShadowChecks;
    private long _nativeShadowMismatches;
    private float _nativeShadowMaxCostDiff;
    private long _nativeFallbacks;

    // Pirate: retain buffers by concurrent search count, not by every ThreadPool
    // thread ever used. The main thread drains this pool after workers have joined.
    private readonly Stack<PathNativeScratch> _nativeScratch = new();
    internal int NativeScratchCount => _nativeScratch.Count;

    internal int NativeMode => _nativeMode;
    internal bool NativeAvailable => _nativeAvailable;
    internal long NativeAStarRuns => Interlocked.Read(ref _nativeAStarRuns);
    internal long NativeBfsRuns => Interlocked.Read(ref _nativeBfsRuns);
    internal long CSharpSoAAStarRuns => Interlocked.Read(ref _csharpSoAAStarRuns);
    internal long CSharpSoABfsRuns => Interlocked.Read(ref _csharpSoABfsRuns);
    internal long NativeShadowChecks => Interlocked.Read(ref _nativeShadowChecks);
    internal long NativeShadowMismatches => Interlocked.Read(ref _nativeShadowMismatches);
    internal float NativeShadowMaxCostDiff => Volatile.Read(ref _nativeShadowMaxCostDiff);
    internal long NativeFallbacks => Interlocked.Read(ref _nativeFallbacks);

    internal Task<PathResultEvent> GetPathForTests(PathRequest request) => GetPath(request);

    internal void SetNativeForTests(
        PathCoreSolveDelegate? astar,
        PathCoreSolveDelegate? bfs,
        BloodRuntime.ReadTrap? readTrap = null)
    {
        lock (_nativeInitLock)
        {
            _nativeSolveAStar = astar;
            _nativeSolveBfs = bfs;
            _readTrap = readTrap;
            _nativeAvailable = astar != null && bfs != null;
            _nativeInitAttempted = true;
            _nativeFailureLogged = false;
        }
    }

    internal void ResetNativeCounters()
    {
        Interlocked.Exchange(ref _nativeAStarRuns, 0);
        Interlocked.Exchange(ref _nativeBfsRuns, 0);
        Interlocked.Exchange(ref _csharpSoAAStarRuns, 0);
        Interlocked.Exchange(ref _csharpSoABfsRuns, 0);
        Interlocked.Exchange(ref _nativeShadowChecks, 0);
        Interlocked.Exchange(ref _nativeShadowMismatches, 0);
        Volatile.Write(ref _nativeShadowMaxCostDiff, 0f);
        Interlocked.Exchange(ref _nativeFallbacks, 0);
    }

    internal void ResetNativeForTests()
    {
        ResetNativeBindings();
        ResetNativeCounters();
    }

    // Pirate: a new path must invalidate a successful binding as well as a failed load.
    private void ResetNativeBindings()
    {
        lock (_nativeInitLock)
        {
            _nativeSolveAStar = null;
            _nativeSolveBfs = null;
            _nativeAvailable = false;
            _readTrap = null;
            _nativeInitAttempted = false;
            _nativeFailureLogged = false;
        }
    }

    private void InitializeNative()
    {
        Subs.CVar(_cfg, PathfindingNativeCVars.PathNative, OnPathNativeModeChanged, true);
        Subs.CVar(_cfg, PathfindingNativeCVars.PathNativeLib, OnPathNativeLibChanged, true);
    }

    private void ShutdownNative()
    {
        DisposeAllNativeGraphs();
        DisposeNativeScratch();
        ResetNativeBindings();
    }

    private void OnPathNativeModeChanged(int mode)
    {
        var previous = _nativeMode;
        _nativeMode = mode;
        ResetNativeInit();
        if (mode == 0 && previous != 0)
        {
            DisposeAllNativeGraphs();
            DisposeNativeScratch();
        }
    }

    private void OnPathNativeLibChanged(string _) => ResetNativeBindings();

    private void ResetNativeInit()
    {
        lock (_nativeInitLock)
        {
            if (!_nativeAvailable)
                _nativeInitAttempted = false;
            _nativeFailureLogged = false;
        }
    }

    private PathNativeScratch RentNativeScratch()
    {
        lock (_nativeScratch)
        {
            if (_nativeScratch.TryPop(out var value))
                return value;
        }

        return new PathNativeScratch();
    }

    private void ReturnNativeScratch(PathNativeScratch value)
    {
        lock (_nativeScratch)
            _nativeScratch.Push(value);
    }

    private void DisposeNativeScratch()
    {
        while (_nativeScratch.TryPop(out var value))
            value.Dispose();
    }

    private string ResolveNativeLibraryPath()
    {
        var configured = _cfg.GetCVar(PathfindingNativeCVars.PathNativeLib);
        if (!string.IsNullOrWhiteSpace(configured))
            return configured;

        var env = Environment.GetEnvironmentVariable("PATH_CORE_LIB");
        if (!string.IsNullOrWhiteSpace(env))
            return env;

        var fileName = OperatingSystem.IsMacOS()
            ? "libpath_core.dylib"
            : OperatingSystem.IsWindows()
                ? "path_core.dll"
                : "libpath_core.so";

        var inNativeDir = Path.Combine(AppContext.BaseDirectory, "native", fileName);
        if (File.Exists(inNativeDir))
            return inNativeDir;

        var besideAssembly = Path.Combine(AppContext.BaseDirectory, fileName);
        if (File.Exists(besideAssembly))
            return besideAssembly;

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 6 && dir != null; i++)
        {
            var candidate = Path.Combine(dir.FullName, "Tools", "native", "path-core", fileName);
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        return string.Empty;
    }

    private bool EnsureNativeLoaded()
    {
        if (_nativeAvailable && _nativeSolveAStar != null && _nativeSolveBfs != null)
            return true;

        lock (_nativeInitLock)
        {
            if (_nativeAvailable && _nativeSolveAStar != null && _nativeSolveBfs != null)
                return true;
            if (_nativeInitAttempted)
                return false;

            _nativeInitAttempted = true;
            var path = ResolveNativeLibraryPath();
            if (string.IsNullOrWhiteSpace(path))
            {
                Log.Warning("path.native is enabled, but libpath_core could not be found (path.native_lib / PATH_CORE_LIB).");
                return false;
            }

            if (!NativeLibrary.TryLoad(path, out var handle))
            {
                Log.Error($"Failed to load native Path library from '{path}'.");
                return false;
            }

            if (Marshal.SizeOf<RawPathArgs>() != 200 ||
                !BloodRuntime.TryBind(handle, "path_core", out var readTrap))
            {
                Log.Error($"Native path core '{path}' has incompatible ABI layout or no trap reader.");
                NativeLibrary.Free(handle);
                return false;
            }

            if (!NativeLibrary.TryGetExport(handle, "path_core_abi_version", out var versionPtr)
                || !NativeLibrary.TryGetExport(handle, "path_core_solve_astar", out var astarPtr)
                || !NativeLibrary.TryGetExport(handle, "path_core_solve_bfs", out var bfsPtr))
            {
                Log.Error($"Native Path library '{path}' is missing required exports (path_core_abi_version / path_core_solve_astar / path_core_solve_bfs).");
                NativeLibrary.Free(handle);
                return false;
            }

            var abiFn = Marshal.GetDelegateForFunctionPointer<PathCoreAbiVersionDelegate>(versionPtr);
            var abi = abiFn();
            if (readTrap() != 0 || abi != ExpectedPathCoreAbi)
            {
                Log.Error($"Native Path library '{path}' ABI version mismatch: got {abi}, expected {ExpectedPathCoreAbi}.");
                NativeLibrary.Free(handle);
                return false;
            }

            BloodRuntime.Retain(handle);
            _readTrap = readTrap;
            _nativeSolveAStar = Marshal.GetDelegateForFunctionPointer<PathCoreSolveDelegate>(astarPtr);
            _nativeSolveBfs = Marshal.GetDelegateForFunctionPointer<PathCoreSolveDelegate>(bfsPtr);
            _nativeAvailable = true;
            Log.Info($"Loaded native Path library '{path}' (ABI {abi}).");
            return true;
        }
    }

    private GridNativeGraph? EnsureNativeGraph(EntityUid gridUid, GridPathfindingComponent comp)
    {
        if (comp.NativeGraph != null)
            return comp.NativeGraph;

        var polys = new List<PathPoly>();
        foreach (var chunk in comp.Chunks.Values)
        {
            var chunkPolys = chunk.Polygons;
            for (var tile = 0; tile < chunkPolys.Length; tile++)
            {
                var list = chunkPolys[tile];
                for (var i = 0; i < list.Count; i++)
                {
                    var poly = list[i];
                    if (poly.IsValid() && poly.GraphUid == gridUid)
                        polys.Add(poly);
                }
            }
        }

        var graph = new GridNativeGraph(gridUid, polys.Count);
        for (var i = 0; i < polys.Count; i++)
            graph.AddNode(polys[i]);
        for (var i = 0; i < polys.Count; i++)
            graph.SyncNodeNeighbors(polys[i]);
        graph.FlushPendingNeighborResync();
        comp.NativeGraph = graph;
        return graph;
    }

    // A managed fallback may span ticks. Resume its frontier instead of starting
    // another native search on every tick. Shadow still checks the final result.
    private bool NeedsNativeSolver(PathRequest request) =>
        _nativeMode == 1 || (_nativeMode != 0 && !request.Started);

    // Build only graphs requested by this tick's batch. Graph mutation must be
    // complete before the parallel read phase starts.
    private void EnsureNativeGraphsReady(int amount)
    {
        if (_nativeMode != 3 && !EnsureNativeLoaded())
            return;

        for (var i = 0; i < amount; i++)
        {
            var request = _pathRequests[i];
            if (!NeedsNativeSolver(request) || request.Task.IsCanceled || _transform.GetGrid(request.Start) is not { } gridUid ||
                !TryComp<GridPathfindingComponent>(gridUid, out var comp) ||
                comp.NativeGraph != null || comp.Chunks.Count == 0)
                continue;

            // No-op and cross-grid queries never enter the flat solver. Building the
            // entire start grid for them could consume the tick's search budget.
            if (request is AStarPathRequest astar &&
                (astar.Start.Equals(astar.End) || _transform.GetGrid(astar.End) != gridUid))
                continue;

            EnsureNativeGraph(gridUid, comp);
            if (_stopwatch.Elapsed >= PathTime)
                break;
        }
    }

    private void DisposeAllNativeGraphs()
    {
        var query = AllEntityQuery<GridPathfindingComponent>();
        while (query.MoveNext(out _, out var comp))
        {
            comp.NativeGraph?.Dispose();
            comp.NativeGraph = null;
        }
    }

    private void OnNativeGridShutdown(GridPathfindingComponent component)
    {
        component.NativeGraph?.Dispose();
        component.NativeGraph = null;
    }

    private static void SyncNativeGraphRemovals(GridNativeGraph graph, List<GridPathfindingChunk> dirt)
    {
        for (var d = 0; d < dirt.Count; d++)
        {
            var chunk = dirt[d];
            var mask = chunk.DirtyTileMask;
            while (mask != 0)
            {
                var index = BitOperations.TrailingZeroCount(mask);
                mask &= mask - 1;
                var oldPolys = chunk.Polygons[index];
                for (var i = 0; i < oldPolys.Count; i++)
                    graph.RemoveNode(oldPolys[i]);
            }

            var damageMask = chunk.DamageDirtyMask;
            while (damageMask != 0)
            {
                var index = BitOperations.TrailingZeroCount(damageMask);
                damageMask &= damageMask - 1;
                var polys = chunk.Polygons[index];
                for (var i = 0; i < polys.Count; i++)
                    graph.UpdateNodeDamage(polys[i]);
            }

            chunk.DamageDirtyMask = 0;
        }
    }

    private void SyncNativePortalEndpoint(PathPoly poly)
    {
        // Newly built nodes will be registered by SyncNativeGraphAdditions below.
        if (poly.NativeNodeId >= 0 && TryComp<GridPathfindingComponent>(poly.GraphUid, out var comp))
            comp.NativeGraph?.SyncNodeNeighbors(poly);
    }

    private static void SyncNativeGraphAdditions(GridNativeGraph graph, List<GridPathfindingChunk> dirt)
    {
        for (var d = 0; d < dirt.Count; d++)
        {
            var chunk = dirt[d];
            var mask = chunk.DirtyTileMask;
            while (mask != 0)
            {
                var index = BitOperations.TrailingZeroCount(mask);
                mask &= mask - 1;
                var polys = chunk.Polygons[index];
                for (var i = 0; i < polys.Count; i++)
                    graph.AddNode(polys[i]);
            }
        }

        for (var d = 0; d < dirt.Count; d++)
        {
            var chunk = dirt[d];
            var mask = chunk.DirtyTileMask;
            while (mask != 0)
            {
                var index = BitOperations.TrailingZeroCount(mask);
                mask &= mask - 1;
                var polys = chunk.Polygons[index];
                for (var i = 0; i < polys.Count; i++)
                {
                    var poly = polys[i];
                    graph.SyncNodeNeighbors(poly);
                    foreach (var neighbor in poly.Neighbors)
                    {
                        if (graph.Owns(neighbor))
                            graph.QueueNeighborResync(neighbor);
                    }
                }
            }
        }

        graph.FlushPendingNeighborResync();
    }

    private readonly struct PreparedQuery
    {
        public readonly GridNativeGraph Graph;
        public readonly PathNativeScratch Scratch;
        public readonly PathSolveParams Params;
        public readonly PathPoly StartPoly;
        public readonly PathPoly? EndPoly;

        public PreparedQuery(
            GridNativeGraph graph,
            PathNativeScratch scratch,
            PathSolveParams parameters,
            PathPoly startPoly,
            PathPoly? endPoly)
        {
            Graph = graph;
            Scratch = scratch;
            Params = parameters;
            StartPoly = startPoly;
            EndPoly = endPoly;
        }
    }

    private bool TryPrepareAStar(AStarPathRequest request, PathNativeScratch scratch, out PreparedQuery query)
    {
        query = default;
        var startPoly = GetPoly(request.Start);
        var endPoly = GetPoly(request.End);
        if (startPoly == null || endPoly == null || !startPoly.IsValid() || !endPoly.IsValid())
            return false;
        if (startPoly.GraphUid != endPoly.GraphUid)
            return false;
        // UtilityOperator uses coordinates relative to a moving target entity.
        // Resolve the requested point in the graph's local frame for the distance test.
        var endPosition = _transform.WithEntityId(request.End, endPoly.GraphUid).Position;
        if (!TryComp<GridPathfindingComponent>(startPoly.GraphUid, out var comp) || comp.NativeGraph == null)
            return false;

        var graph = comp.NativeGraph;
        if (!graph.Owns(startPoly) || !graph.Owns(endPoly))
            return false;

        var startId = startPoly.NativeNodeId;
        var endId = endPoly.NativeNodeId;
        if (startId < 0 || endId < 0 || startId >= graph.NodeCount || endId >= graph.NodeCount)
            return false;
        if (!ReferenceEquals(graph.GetPoly(startId), startPoly) || !ReferenceEquals(graph.GetPoly(endId), endPoly))
            return false;

        scratch.EnsureNodeCapacity(graph.NodeCount);
        scratch.OutCounts[0] = 0;
        var distanceSq = request.Distance > 0f ? request.Distance * request.Distance : 0f;
        var parameters = new PathSolveParams(
            startId,
            endId,
            scratch.NextStamp(),
            PathNativeConstants.NodeLimit,
            request.CollisionLayer,
            request.CollisionMask,
            (uint) request.Flags,
            endPosition.X,
            endPosition.Y,
            distanceSq,
            0u,
            PathNativeConstants.SolveFlagValidateIndices);
        query = new PreparedQuery(graph, scratch, parameters, startPoly, endPoly);
        return true;
    }

    private bool TryPrepareBfs(BFSPathRequest request, PathNativeScratch scratch, uint pickSeed, out PreparedQuery query)
    {
        query = default;
        var startPoly = GetPoly(request.Start);
        if (startPoly == null || !startPoly.IsValid())
            return false;
        if (!TryComp<GridPathfindingComponent>(startPoly.GraphUid, out var comp) || comp.NativeGraph == null)
            return false;

        var graph = comp.NativeGraph;
        if (!graph.Owns(startPoly))
            return false;

        var startId = startPoly.NativeNodeId;
        if (startId < 0 || startId >= graph.NodeCount)
            return false;
        if (!ReferenceEquals(graph.GetPoly(startId), startPoly))
            return false;

        scratch.EnsureNodeCapacity(graph.NodeCount);
        scratch.OutCounts[0] = 0;
        var limit = (uint) Math.Clamp(request.ExpansionLimit, 0, PathNativeConstants.NodeLimit);
        var parameters = new PathSolveParams(
            startId,
            -1,
            scratch.NextStamp(),
            limit,
            request.CollisionLayer,
            request.CollisionMask,
            (uint) request.Flags,
            0f,
            0f,
            0f,
            pickSeed,
            PathNativeConstants.SolveFlagValidateIndices);
        query = new PreparedQuery(graph, scratch, parameters, startPoly, null);
        return true;
    }

    private uint NextBfsPickSeed()
    {
        lock (_random)
        {
            return (uint) _random.Next(int.MaxValue);
        }
    }

    private static RawPathArgs BuildRawArgs(in PreparedQuery query)
    {
        var graph = query.Graph;
        var scratch = query.Scratch;
        var p = query.Params;
        return new RawPathArgs
        {
            CenterXPtr = graph.CenterXPtr,
            CenterYPtr = graph.CenterYPtr,
            NodeFlagsPtr = graph.NodeFlagsPtr,
            NodeLayerPtr = graph.NodeLayerPtr,
            NodeMaskPtr = graph.NodeMaskPtr,
            NodeDamagePtr = graph.NodeDamagePtr,
            NeighborCountPtr = graph.NeighborCountPtr,
            NeighborsPtr = graph.NeighborsPtr,
            StampPtr = scratch.StampPtr,
            GScorePtr = scratch.GScorePtr,
            CameFromPtr = scratch.CameFromPtr,
            HeapFPtr = scratch.HeapFPtr,
            HeapNodePtr = scratch.HeapNodePtr,
            VisitedPtr = scratch.VisitedPtr,
            OutRoutePtr = scratch.OutRoutePtr,
            OutCountsPtr = scratch.OutCountsPtr,
            NodeCount = (uint) graph.NodeCount,
            NeighborStride = PathNativeConstants.NeighborStride,
            HeapCap = PathNativeConstants.HeapCap,
            VisitedCap = PathNativeConstants.VisitedCap,
            OutRouteCap = PathNativeConstants.OutRouteCap,
            StartNode = p.StartNode,
            EndNode = p.EndNode,
            CurrentStamp = p.CurrentStamp,
            NodeLimit = p.NodeLimit,
            ReqLayer = p.ReqLayer,
            ReqMask = p.ReqMask,
            ReqFlags = p.ReqFlags,
            EndX = p.EndX,
            EndY = p.EndY,
            DistanceSq = p.DistanceSq,
            BfsPickSeed = p.BfsPickSeed,
            SolveFlags = p.SolveFlags,
            Pad0 = 0,
        };
    }

    private PathResult ApplyNativeRouteResult(PathRequest request, in PreparedQuery query, int status, ref long runs)
    {
        PathResult Fallback()
        {
            Interlocked.Increment(ref _nativeFallbacks);
            return request is AStarPathRequest astar
                ? UpdateAStarPath(astar)
                : UpdateBFSPath(_random, (BFSPathRequest) request);
        }

        if (status == PathNativeConstants.StatusNoPath)
        {
            Interlocked.Increment(ref runs);
            return PathResult.NoPath;
        }

        var scratch = query.Scratch;
        var routeLen = scratch.OutCounts[0];
        if (status != PathNativeConstants.StatusPath ||
            routeLen <= 0 || routeLen > scratch.OutRoute.Length || routeLen > query.Graph.NodeCount ||
            scratch.OutRoute[0] != query.Params.StartNode || scratch.OutRoute[routeLen - 1] != scratch.OutCounts[3])
            return Fallback();

        // Both solvers reconstruct the route from this search's stamped parent chain.
        // Check it while mapping node IDs, before publishing any part of the path.
        var route = new List<PathPoly>(routeLen);
        var previous = -1;
        for (var i = 0; i < routeLen; i++)
        {
            var id = scratch.OutRoute[i];
            var poly = query.Graph.GetPoly(id);
            if (poly == null || !poly.IsValid() ||
                scratch.Stamp[id] != query.Params.CurrentStamp || scratch.CameFrom[id] != previous)
                return Fallback();
            route.Add(poly);
            previous = id;
        }

        // A* may stop within range. BFS chooses any visited node.
        if (query.EndPoly != null && previous != query.Params.EndNode &&
            (query.Params.DistanceSq <= 0f ||
             Vector2.DistanceSquared(route[^1].Box.Center, new Vector2(query.Params.EndX, query.Params.EndY)) > query.Params.DistanceSq))
            return Fallback();

        Interlocked.Increment(ref runs);
        request.Polys = route;
        return PathResult.Path;
    }

    private PathResult ProcessNativeAStarPath(AStarPathRequest request, PathNativeScratch scratch)
    {
        if (_nativeMode == 1)
        {
            var baseline = UpdateAStarPath(request);
            if (baseline == PathResult.Path || baseline == PathResult.NoPath)
                VerifyShadowAStar(request, scratch, baseline);
            return baseline;
        }

        if (request.Start.Equals(request.End))
            return PathResult.Path;
        if (request.Task.IsCanceled)
            return PathResult.NoPath;

        if (_nativeMode == 3)
        {
            if (!TryPrepareAStar(request, scratch, out var query))
            {
                Interlocked.Increment(ref _nativeFallbacks);
                return UpdateAStarPath(request);
            }

            var rc = PathfindingSoASolver.SolveAStar(query.Graph, query.Scratch, query.Params);
            return ApplyNativeRouteResult(request, query, rc, ref _csharpSoAAStarRuns);
        }

        if (!EnsureNativeLoaded() || _nativeSolveAStar == null)
        {
            Interlocked.Increment(ref _nativeFallbacks);
            return UpdateAStarPath(request);
        }

        if (!TryPrepareAStar(request, scratch, out var nativeQuery))
        {
            Interlocked.Increment(ref _nativeFallbacks);
            return UpdateAStarPath(request);
        }

        var args = BuildRawArgs(nativeQuery);
        var status = _nativeSolveAStar(ref args);
        if (_readTrap?.Invoke() is > 0)
            status = -1;
        if (status != PathNativeConstants.StatusPath && status != PathNativeConstants.StatusNoPath)
        {
            Interlocked.Increment(ref _nativeFallbacks);
            if (!_nativeFailureLogged)
            {
                _nativeFailureLogged = true;
                Log.Warning($"path_core_solve_astar returned {status}; falling back to C# baseline for this request.");
            }
            return UpdateAStarPath(request);
        }

        return ApplyNativeRouteResult(request, nativeQuery, status, ref _nativeAStarRuns);
    }

    private PathResult ProcessNativeBFSPath(BFSPathRequest request, PathNativeScratch scratch)
    {
        if (_nativeMode == 1)
        {
            var baseline = UpdateBFSPath(_random, request);
            if (baseline == PathResult.Path || baseline == PathResult.NoPath)
                VerifyShadowBfs(request, scratch, baseline);
            return baseline;
        }

        if (request.Task.IsCanceled)
            return PathResult.NoPath;

        if (_nativeMode == 3)
        {
            var seed = NextBfsPickSeed();
            if (!TryPrepareBfs(request, scratch, seed, out var query))
            {
                Interlocked.Increment(ref _nativeFallbacks);
                return UpdateBFSPath(_random, request);
            }

            var rc = PathfindingSoASolver.SolveBfs(query.Graph, query.Scratch, query.Params);
            return ApplyNativeRouteResult(request, query, rc, ref _csharpSoABfsRuns);
        }

        if (!EnsureNativeLoaded() || _nativeSolveBfs == null)
        {
            Interlocked.Increment(ref _nativeFallbacks);
            return UpdateBFSPath(_random, request);
        }

        var pickSeed = NextBfsPickSeed();
        if (!TryPrepareBfs(request, scratch, pickSeed, out var nativeQuery))
        {
            Interlocked.Increment(ref _nativeFallbacks);
            return UpdateBFSPath(_random, request);
        }

        var args = BuildRawArgs(nativeQuery);
        var status = _nativeSolveBfs(ref args);
        if (_readTrap?.Invoke() is > 0)
            status = -1;
        if (status != PathNativeConstants.StatusPath && status != PathNativeConstants.StatusNoPath)
        {
            Interlocked.Increment(ref _nativeFallbacks);
            if (!_nativeFailureLogged)
            {
                _nativeFailureLogged = true;
                Log.Warning($"path_core_solve_bfs returned {status}; falling back to C# baseline for this request.");
            }
            return UpdateBFSPath(_random, request);
        }

        return ApplyNativeRouteResult(request, nativeQuery, status, ref _nativeBfsRuns);
    }

    private void RecordShadowMismatch(string detail)
    {
        var count = Interlocked.Increment(ref _nativeShadowMismatches);
        Log.Error($"Pathfinding native shadow mismatch #{count}: {detail}");
    }

    private static void RecordShadowMaxCostDiff(ref float maxDiffField, float diff)
    {
        if (diff <= 0f)
            return;
        var current = Volatile.Read(ref maxDiffField);
        while (diff > current)
        {
            var previous = Interlocked.CompareExchange(ref maxDiffField, diff, current);
            if (previous == current)
                break;
            current = previous;
        }
    }

    private bool TryGetRouteEdgeCost(PathRequest request, PathPoly from, PathPoly to, out float cost)
    {
        cost = from.Neighbors.Contains(to) ? GetTileCost(request, from, to) : 0f;
        return cost > 0f && float.IsFinite(cost);
    }

    private bool TryValidateAStarRoute(
        AStarPathRequest request,
        List<PathPoly> route,
        PathPoly startPoly,
        PathPoly endPoly,
        out float cost,
        out string error)
    {
        cost = 0f;
        error = string.Empty;
        if (route.Count == 0)
        {
            error = "empty route";
            return false;
        }
        if (!ReferenceEquals(route[0], startPoly))
        {
            error = "route does not start at start poly";
            return false;
        }

        var last = route[route.Count - 1];
        var distanceSq = request.Distance > 0f ? request.Distance * request.Distance : 0f;
        var arrived = ReferenceEquals(last, endPoly) ||
                      (distanceSq > 0f &&
                       Vector2.DistanceSquared(last.Box.Center,
                           _transform.WithEntityId(request.End, last.GraphUid).Position) <= distanceSq);
        if (!arrived)
        {
            error = "route does not arrive at end or within distance";
            return false;
        }

        for (var i = 0; i < route.Count; i++)
        {
            var poly = route[i];
            if (poly == null || !poly.IsValid())
            {
                error = $"route node {i} is invalid";
                return false;
            }

            if (i == 0)
                continue;

            var prev = route[i - 1];
            if (!TryGetRouteEdgeCost(request, prev, poly, out var tileCost))
            {
                error = $"route missing or impassable edge {i - 1}->{i}";
                return false;
            }
            cost += tileCost;
        }

        return true;
    }

    private bool TryValidateNativeAStarRoute(
        AStarPathRequest request,
        in PreparedQuery query,
        out float cost,
        out string error)
    {
        cost = 0f;
        error = string.Empty;
        var scratch = query.Scratch;
        var routeLen = scratch.OutCounts[0];
        if (routeLen <= 0 || routeLen > scratch.OutRoute.Length)
        {
            error = $"invalid native route length {routeLen}";
            return false;
        }

        var prev = query.Graph.GetPoly(scratch.OutRoute[0]);
        if (prev == null || !ReferenceEquals(prev, query.StartPoly))
        {
            error = "native route does not start at start poly";
            return false;
        }
        if (!prev.IsValid())
        {
            error = "native start poly invalid";
            return false;
        }

        for (var i = 1; i < routeLen; i++)
        {
            var poly = query.Graph.GetPoly(scratch.OutRoute[i]);
            if (poly == null || !poly.IsValid())
            {
                error = $"native route node {i} is invalid";
                return false;
            }
            if (!TryGetRouteEdgeCost(request, prev, poly, out var tileCost))
            {
                error = $"native route missing or impassable edge {i - 1}->{i}";
                return false;
            }
            cost += tileCost;
            prev = poly;
        }

        var endPoly = query.EndPoly;
        var distanceSq = request.Distance > 0f ? request.Distance * request.Distance : 0f;
        var arrived = (endPoly != null && ReferenceEquals(prev, endPoly)) ||
                      (distanceSq > 0f &&
                       Vector2.DistanceSquared(prev.Box.Center,
                           _transform.WithEntityId(request.End, prev.GraphUid).Position) <= distanceSq);
        if (!arrived)
        {
            error = "native route does not arrive at end or within distance";
            return false;
        }

        return true;
    }

    private void VerifyShadowAStar(AStarPathRequest request, PathNativeScratch scratch, PathResult baselineResult)
    {
        if (request.Start.Equals(request.End))
            return;
        if (!EnsureNativeLoaded() || _nativeSolveAStar == null)
        {
            Interlocked.Increment(ref _nativeFallbacks);
            return;
        }
        if (!TryPrepareAStar(request, scratch, out var query))
        {
            Interlocked.Increment(ref _nativeFallbacks);
            return;
        }

        var args = BuildRawArgs(query);
        var status = _nativeSolveAStar(ref args);
        if (_readTrap?.Invoke() is > 0)
            status = -1;
        if (status != PathNativeConstants.StatusPath && status != PathNativeConstants.StatusNoPath)
        {
            Interlocked.Increment(ref _nativeFallbacks);
            return;
        }

        Interlocked.Increment(ref _nativeShadowChecks);
        var expectedPath = baselineResult == PathResult.Path;
        var actualPath = status == PathNativeConstants.StatusPath;
        if (expectedPath != actualPath)
        {
            RecordShadowMismatch(
                $"A* result mismatch baseline={(expectedPath ? "Path" : "NoPath")} native={(actualPath ? "Path" : "NoPath")} start={request.Start} end={request.End}");
            return;
        }
        if (!expectedPath)
            return;

        var endPoly = query.EndPoly!;
        if (!TryValidateAStarRoute(request, request.Polys, query.StartPoly, endPoly, out var baselineCost, out var baselineError))
        {
            RecordShadowMismatch($"A* baseline route invalid: {baselineError}");
            return;
        }
        if (!TryValidateNativeAStarRoute(request, query, out var nativeCost, out var nativeError))
        {
            RecordShadowMismatch($"A* native route invalid: {nativeError}");
            return;
        }

        if (!float.IsFinite(baselineCost) || !float.IsFinite(nativeCost))
        {
            RecordShadowMismatch("Non-finite A* route cost");
            return;
        }

        var diff = MathF.Abs(baselineCost - nativeCost);
        RecordShadowMaxCostDiff(ref _nativeShadowMaxCostDiff, diff);
        var tol = MathF.Max(1e-3f, 1e-5f * MathF.Max(MathF.Abs(baselineCost), MathF.Abs(nativeCost)));
        if (diff > tol)
        {
            RecordShadowMismatch($"A* cost mismatch baseline={baselineCost:G9} native={nativeCost:G9} diff={diff:G9}");
        }
    }

    private bool TryValidateBfsRoute(
        PathRequest request,
        List<PathPoly> route,
        PathPoly startPoly,
        out string error)
    {
        error = string.Empty;
        if (route.Count == 0)
        {
            error = "empty BFS route";
            return false;
        }
        if (!ReferenceEquals(route[0], startPoly))
        {
            error = "BFS route does not start at start poly";
            return false;
        }
        for (var i = 0; i < route.Count; i++)
        {
            var poly = route[i];
            if (poly == null || !poly.IsValid())
            {
                error = $"BFS route node {i} invalid";
                return false;
            }
            if (i > 0 && !TryGetRouteEdgeCost(request, route[i - 1], poly, out _))
            {
                error = $"BFS route missing or impassable edge {i - 1}->{i}";
                return false;
            }
        }
        return true;
    }

    private bool TryValidateNativeBfsRoute(BFSPathRequest request, in PreparedQuery query, out string error)
    {
        error = string.Empty;
        var scratch = query.Scratch;
        var routeLen = scratch.OutCounts[0];
        if (routeLen <= 0 || routeLen > scratch.OutRoute.Length)
        {
            error = $"invalid native BFS route length {routeLen}";
            return false;
        }

        var prev = query.Graph.GetPoly(scratch.OutRoute[0]);
        if (prev == null || !ReferenceEquals(prev, query.StartPoly))
        {
            error = "native BFS route does not start at start poly";
            return false;
        }
        if (!prev.IsValid())
        {
            error = "native BFS start poly invalid";
            return false;
        }

        for (var i = 1; i < routeLen; i++)
        {
            var poly = query.Graph.GetPoly(scratch.OutRoute[i]);
            if (poly == null || !poly.IsValid())
            {
                error = $"native BFS route node {i} invalid";
                return false;
            }
            if (!TryGetRouteEdgeCost(request, prev, poly, out _))
            {
                error = $"native BFS route missing or impassable edge {i - 1}->{i}";
                return false;
            }
            prev = poly;
        }

        return true;
    }

    private void VerifyShadowBfs(BFSPathRequest request, PathNativeScratch scratch, PathResult baselineResult)
    {
        if (!EnsureNativeLoaded() || _nativeSolveBfs == null)
        {
            Interlocked.Increment(ref _nativeFallbacks);
            return;
        }
        if (!TryPrepareBfs(request, scratch, ShadowBfsPickSeed, out var query))
        {
            Interlocked.Increment(ref _nativeFallbacks);
            return;
        }

        var args = BuildRawArgs(query);
        var status = _nativeSolveBfs(ref args);
        if (_readTrap?.Invoke() is > 0)
            status = -1;
        if (status != PathNativeConstants.StatusPath && status != PathNativeConstants.StatusNoPath)
        {
            Interlocked.Increment(ref _nativeFallbacks);
            return;
        }

        Interlocked.Increment(ref _nativeShadowChecks);
        var expectedPath = baselineResult == PathResult.Path;
        var actualPath = status == PathNativeConstants.StatusPath;
        if (expectedPath != actualPath)
        {
            RecordShadowMismatch(
                $"BFS result mismatch baseline={(expectedPath ? "Path" : "NoPath")} native={(actualPath ? "Path" : "NoPath")} start={request.Start}");
            return;
        }
        if (!expectedPath)
            return;

        if (!TryValidateBfsRoute(request, request.Polys, query.StartPoly, out var baselineError))
        {
            RecordShadowMismatch($"BFS baseline route invalid: {baselineError}");
            return;
        }
        if (!TryValidateNativeBfsRoute(request, query, out var nativeError))
        {
            RecordShadowMismatch($"BFS native route invalid: {nativeError}");
        }
    }
}
