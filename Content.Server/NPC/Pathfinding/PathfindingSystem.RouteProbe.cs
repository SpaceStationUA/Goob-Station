// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;
using Content.Server._Pirate.Native;

namespace Content.Server.NPC.Pathfinding;

// Pirate: manual benchmark only. Every request is solved twice against the very same graph.
// Scratch buffers, stamps and trap readers must be separate.
public sealed partial class PathfindingSystem
{
    private static class RouteProbe
    {
        private sealed class Reference
        {
            private readonly PathCoreSolveDelegate _astar;
            private readonly PathCoreSolveDelegate _bfs;
            private readonly BloodRuntime.ReadTrap _trap;

            public Reference(string key)
            {
                var lib = NativeLibrary.Load(Environment.GetEnvironmentVariable(key) ?? throw new InvalidOperationException(key));
                if (!BloodRuntime.TryBind(lib, "path_core", out var readTrap))
                    throw new InvalidOperationException("Missing trap reader");
                _trap = readTrap;
                _astar = Marshal.GetDelegateForFunctionPointer<PathCoreSolveDelegate>(NativeLibrary.GetExport(lib, "path_core_solve_astar"));
                _bfs = Marshal.GetDelegateForFunctionPointer<PathCoreSolveDelegate>(NativeLibrary.GetExport(lib, "path_core_solve_bfs"));
                BloodRuntime.Retain(lib);
            }

            public int Solve(bool bfs, in PreparedQuery query, PathNativeScratch scratch)
            {
                scratch.EnsureNodeCapacity(query.Graph.NodeCount);
                scratch.OutCounts[0] = 0;
                var q = new PreparedQuery(query.Graph, scratch, query.Params, query.StartPoly, query.EndPoly);
                var args = BuildRawArgs(q);
                args.CurrentStamp = scratch.NextStamp();
                var handler = bfs ? _bfs : _astar;
                var code = handler(ref args);
                if (_trap() != 0)
                    throw new InvalidOperationException("Reference path library trapped");
                return code;
            }
        }

        private static readonly Reference Prior = new("PATH_PRIOR_LIB");
        private static readonly Reference Diagnostic = new("PATH_REASONS_LIB");
        private static readonly ThreadLocal<PathNativeScratch> Copy = new(() => new PathNativeScratch(), true);
        private static readonly ConcurrentDictionary<int, int> Reasons = new();
        private static readonly long[] Calls = new long[6];
        private static long _vertices;
        private static long _failed;

        private static void Reject(string reason)
        {
            Interlocked.Increment(ref _failed);
            throw new InvalidOperationException("Path parity failed: " + reason);
        }

        public static void Compare(bool bfs, in PreparedQuery query, int actual)
        {
            var copy = Copy.Value!;
            var before = Prior.Solve(bfs, query, copy);
            if (actual != before || actual < 0 || actual > 2)
                Reject($"bfs={bfs}, previous={before}, candidate={actual}");
            Interlocked.Increment(ref Calls[(bfs ? 3 : 0) + actual]);
            if (actual == PathNativeConstants.StatusFallback)
            {
                var source = Diagnostic.Solve(bfs, query, copy);
                if (source < 200 || source > 650)
                    Reject("cannot classify fallback, diagnostic returned " + source);
                Reasons.AddOrUpdate(source, 1, static (_, v) => v + 1);
                return;
            }

            var active = query.Scratch;
            if (!active.OutCounts.AsSpan(0, 4).SequenceEqual(copy.OutCounts.AsSpan(0, 4)))
                Reject("different counts");
            var n = active.OutCounts[0];
            if (!active.OutRoute.AsSpan(0, n).SequenceEqual(copy.OutRoute.AsSpan(0, n)))
                Reject("different node sequence");
            if (bfs && !active.Visited.AsSpan(0, active.OutCounts[2]).SequenceEqual(copy.Visited.AsSpan(0, copy.OutCounts[2])))
                Reject("different BFS visitation");
            for (var i = 0; i < n; ++i)
            {
                var idx = active.OutRoute[i];
                if (BitConverter.SingleToInt32Bits(active.GScore[idx]) != BitConverter.SingleToInt32Bits(copy.GScore[idx]))
                    Reject("different route cost");
            }
            Interlocked.Add(ref _vertices, n);
        }

        public static void Report()
        {
            Console.WriteLine($"RouteParity AStar={Calls[0]}/{Calls[1]}/{Calls[2]} BFS={Calls[3]}/{Calls[4]}/{Calls[5]} vertices={_vertices} errors={_failed}");
            foreach (var kv in Reasons)
                Console.WriteLine($"FallbackLine line={kv.Key} count={kv.Value}");
            if (_failed != 0 || _vertices == 0 || Calls[0] == 0 || Calls[3] == 0)
                throw new InvalidOperationException("Unverified routes");
        }
    }

    public static void CheckPairedRoutes() => RouteProbe.Report();
}
