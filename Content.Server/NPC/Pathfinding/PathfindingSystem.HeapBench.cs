// SPDX-License-Identifier: AGPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Content.Server._Pirate.Native;
using Watch = System.Diagnostics.Stopwatch;

namespace Content.Server.NPC.Pathfinding;

public sealed partial class PathfindingSystem
{
    public bool CollectQueries;
    private readonly List<PreparedQuery> _recorded = new();

    public void MeasureCandidates(string map)
    {
        var variants = new [] { "base", "hole", "both", "tight", "early", "all" };
        var rng = new Random(18872);
        foreach (var isBfs in new [] { false, true })
        {
            var kernels = new PathCoreSolveDelegate[variants.Length];
            var traps = new BloodRuntime.ReadTrap[variants.Length];
            for (var m = 0; m < variants.Length; m++)
            {
                var file = Path.Combine(Environment.GetEnvironmentVariable("PATH_CANDIDATES")!, variants[m]+".so");
                var handle = NativeLibrary.Load(file);
                if (!BloodRuntime.TryBind(handle, "path_core", out traps[m]))
                    throw new InvalidOperationException("no trap");
                var symbol = "path_core_solve_" + (isBfs ? "bfs" : "astar");
                kernels[m] = Marshal.GetDelegateForFunctionPointer<PathCoreSolveDelegate>(NativeLibrary.GetExport(handle, symbol));
                BloodRuntime.Retain(handle);
            }

            var group = _recorded.Where(q => (q.EndPoly == null) == isBfs).ToArray();
            using var scratch = new PathNativeScratch();
            scratch.EnsureNodeCapacity(group.Max(q => q.Graph.NodeCount));
            var list = group.Select(q => BuildRawArgs(new PreparedQuery(q.Graph, scratch, q.Params, q.StartPoly, q.EndPoly))).ToArray();
            var refs = new List<(int status,int[] counts, int[] route,int[] visited)>();
            long nodes = 0, routes = 0;
            for (var m = 0; m < variants.Length; m++)
            {
                var i = 0;
                foreach (ref var args in list.AsSpan())
                {
                    args.CurrentStamp = scratch.NextStamp();
                    var status = kernels[m](ref args);
                    if (traps[m]() != 0 || status is < 0 or > 1)
                        throw new InvalidOperationException($"bad status={status}");
                    int[] counts = scratch.OutCounts, route = scratch.OutRoute, visited = scratch.Visited;
                    if (m == 0)
                    {
                        refs.Add((status, counts.ToArray(), route[..counts[0]], visited[..counts[2]]));
                        nodes += counts[1];
                        routes += counts[0];
                    }
                    else
                    {
                        var prev = refs[i];
                        if (prev.status != status || !prev.counts.AsSpan().SequenceEqual(counts) ||
                            !prev.route.AsSpan().SequenceEqual(route.AsSpan(0,counts[0])) ||
                            !prev.visited.AsSpan().SequenceEqual(visited.AsSpan(0,counts[2])))
                            throw new InvalidOperationException($"changed {variants[m]} bfs={isBfs} index={i}");
                    }
                    i++;
                }
            }
            Console.WriteLine($"PathsOK map={map} bfs={isBfs} matched={list.Length} nodeCount={scratch.Stamp.Length} variants={variants.Length} expanded={nodes} routeNodes={routes}");
            var order = Enumerable.Range(0, variants.Length).ToArray();
            var repeat = Math.Clamp((int)(180000 / Math.Max(nodes,1L)),1,12);
            for (var r=-3; r<16; r++)
            {
                rng.Shuffle(list);
                rng.Shuffle(order);
                foreach (var m in order)
                {
                    var stamp = Watch.GetTimestamp();
                    for (var k = 0; k < repeat; k++)
                    foreach (ref var args in list.AsSpan())
                    {
                        args.CurrentStamp = scratch.NextStamp();
                        if (kernels[m](ref args) is < 0 or > 1 || traps[m]() != 0)
                            throw new InvalidOperationException("bad timing call");
                    }
                    var us = Watch.GetElapsedTime(stamp).TotalMicroseconds / (repeat * list.Length);
                    if (r>=0)
                        Console.WriteLine($"PathProbe map={map} bfs={isBfs} r={r} mode={variants[m]} us={us:F4}");
                }
            }
        }
        _recorded.Clear();
    }
}
