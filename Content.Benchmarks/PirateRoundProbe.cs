// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime;
using System.Threading.Tasks;
using Content.IntegrationTests;
using Content.Server.Atmos;
using Content.Server.NPC.Pathfinding;
using Content.Server.Power;
using Content.Shared.Warps;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Robust.Server.GameStates;
using Robust.Server.Physics;
using Robust.Shared;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Random;
using Robust.Shared.Utility;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Content.Benchmarks;

public static class PirateRoundProbe
{
    private sealed class Row
    {
        public long Bytes;
        public long Ticks;
        public int Count;
        public readonly double[] Times = new double[2048];
    }

    public static async Task RunAsync(string map, string build, bool record)
    {
        ProgramShared.PathOffset = "";
        PoolManager.Startup();
        try
        {
            var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true },
                testContext: new ExternalTestContext("PirateTick", StreamWriter.Null));
            try
            {
                Console.WriteLine($"SCENE legacy={build=="control"} server={typeof(Content.Server.Body.Systems.MetabolizerSystem).Module.ModuleVersionId} shared={typeof(Solution).Module.ModuleVersionId}");
                var server = pair.Server;
                var em = server.ResolveDependency<IEntityManager>();
                var cfg = server.CfgMan;
                cfg.SetCVar(CVars.NetTickrate, 45);
                cfg.SetCVar(PvsNativeCVars.NetPvsNative, 2);
                cfg.SetCVar(PvsNativeCVars.NetPvsNativeWire, true);
                cfg.SetCVar(PhysicsNativeCVars.BroadphaseNative, 2);
                cfg.SetCVar(PhysicsNativeCVars.SolverNative, 2);
                cfg.SetCVar(PowerNativeCVars.PowerNative, 2);
                cfg.SetCVar(PathfindingNativeCVars.PathNative, 2);
                cfg.SetCVar(AtmosNativeCVars.AtmosNative, 2);
                server.ResolveDependency<IRobustRandom>().SetSeed(42);
                await server.WaitPost(() =>
                {
                    var opts = DeserializationOptions.Default with { InitializeMaps = true };
                    if (!em.System<MapLoaderSystem>().TryLoadMap(new ResPath($"Maps/_Goobstation/{map}.yml"), out _, out _, opts))
                        throw new InvalidOperationException("Map load failed");
                    var pos = em.AllComponentsList<WarpPointComponent>()
                        .OrderBy(x => x.Component.Location)
                        .Select(x => em.GetComponent<TransformComponent>(x.Uid).Coordinates)
                        .ToArray();
                    for (var i = 0; i < 60; ++i)
                        em.SpawnEntity("MobHuman", pos[i % pos.Length]);
                });
                await server.WaitRunTicks(700);
                const int iters = 800;
                Console.WriteLine($"SIM {map} tickrate={server.Timing.TickRate} gc_server={GCSettings.IsServerGC} DATAS={Environment.GetEnvironmentVariable("DOTNET_GCDynamicAdaptationMode")} count={em.Count<MetaDataComponent>()} cpu={Environment.ProcessorCount}");
                var rows = new Dictionary<string,Row>();
                EntitySystemManager.BenchTime = (name, ticks, bytes) =>
                {
                    if (!rows.TryGetValue(name, out var row))
                        rows.Add(name, row = new Row());
                    row.Times[row.Count++ % row.Times.Length] = ticks * 1e6 / Stopwatch.Frequency;
                    row.Ticks += ticks;
                    row.Bytes += bytes;
                };
                await server.WaitRunTicks(1);
                foreach (var row in rows.Values) {row.Count=0;row.Bytes=0;row.Ticks=0;}
                var measurements = new double[iters];
                using var process = Process.GetCurrentProcess();
                var cpu = process.TotalProcessorTime;
                var allocated = GC.GetTotalAllocatedBytes();
                var pauses = GC.GetTotalPauseDuration();
                var cycles = GC.CollectionCount(0);
                var gen2 = GC.CollectionCount(2);
                for (var i = 0; i < iters; ++i)
                {
                    var start = Stopwatch.GetTimestamp();
                    await server.WaitRunTicks(1);
                    measurements[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                }
                var gcMs = (GC.GetTotalPauseDuration() - pauses).TotalMilliseconds;
                var cpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds;
                var alloc = GC.GetTotalAllocatedBytes() - allocated;
                EntitySystemManager.BenchTime = null;
                Array.Sort(measurements);
                Console.WriteLine($"TICK {map} avg={measurements.Average():F3} p50={measurements[399]:F3} p95={measurements[759]:F3} p99={measurements[791]:F3} cpu={cpuMs/iters:F3} bytes={alloc/iters} pauses_ms={gcMs:F2} gen0={GC.CollectionCount(0)-cycles} gen2={GC.CollectionCount(2)-gen2}");
                var peaks=rows.Where(x=>x.Key is "BrainOxygenSystem" or "AtmosAlertsComputerSystem" or "PassiveDamageSystem").ToArray();
                var timing=Enumerable.Range(0,iters).Select(idx=>peaks.Sum(k=>k.Value.Times[idx])).ToArray();
                Console.WriteLine($"HERD n={peaks.Length} mean={timing.Average():F2} p95={timing.Order().ElementAt(759):F2} p99={timing.Order().ElementAt(791):F2} max={timing.Max():F2} over1ms={timing.Count(t=>t>1000)}");
                var selected = rows.OrderByDescending(x => x.Value.Ticks).Take(47).Concat(rows.OrderByDescending(x => x.Value.Bytes).Take(15)).Concat(rows.Where(x=>x.Key.Contains("XATMagnet") || x.Key.Contains("Screenshake") || x.Key.Contains("PassiveDamage") || x.Key.Contains("AtmosAlertsComputer"))).DistinctBy(x => x.Key);
                foreach (var (name,row) in selected)
                {
                    var vals = row.Times.Take(row.Count).Order().ToArray();
                    if (vals.Length == 0) continue;
                    Console.WriteLine($"PROFILE {name} count={row.Count} us={row.Ticks * 1e6 / Stopwatch.Frequency / iters:F2} p95={vals[(int)(0.95*vals.Length)]:F2} p99={vals[(int)(0.99*vals.Length)]:F2} max={vals[^1]:F2} B={row.Bytes/iters}");
                }
                Micro(build);
                if (rows.Count == 0) throw new InvalidOperationException("No simulation ticks");
            }
            finally
            {
                EntitySystemManager.BenchTime = null;
                await pair.DisposeAsync();
            }
        }
        finally
        {
            PoolManager.Shutdown();
        }
    }

    private static ReagentId _escape;
    private static void Micro(string build)
    {
        static void Bench(string build, string name, Func<int> work)
        {
            const int n=20000;
            long sum=0;
            for(int i=0;i<n;++i) sum+=work();
            var ns=new double[13];
            var allocated=GC.GetAllocatedBytesForCurrentThread();
            for(int batch=0;batch<ns.Length;batch++)
            {
                var start=Stopwatch.GetTimestamp();
                for(int i=0;i<n;++i) sum+=work();
                ns[batch]=Stopwatch.GetElapsedTime(start).TotalNanoseconds / n;
            }
            var b=GC.GetAllocatedBytesForCurrentThread()-allocated;
            Array.Sort(ns);
            Console.WriteLine($"CHEM build={build} name={name} p50ns={ns[6]:F3} bytes={(double)b/(n*ns.Length):F2} check={sum}");
        }
        foreach(var n in new[]{1,8,32})
        {
            var list=Enumerable.Range(0,n).Select(i=>new ReagentQuantity("Probe"+i,FixedPoint2.New(i+1))).ToArray();
            var solution=new Solution(list);
            int Scan()
            {
                var total=0;
                foreach (var q in solution) total+=q.Quantity.Int();
                return total;
            }
            if (Scan()!=n*(n+1)/2 || !solution.SequenceEqual(list))
                throw new InvalidOperationException("Incorrect solution");
            Bench(build,"scan"+n,Scan);
        }
        Bench(build,"newid",() =>
        {
            _escape=new ReagentId("Water", null);
            return 1 + _escape.Data!.Count;
        });
        var data=new List<ReagentData> { new DnaData { DNA="X" } };
        Bench(build,"withdata",() =>
        {
            _escape=new ReagentId("Blood",data);
            return _escape.Data!.Count;
        });
        if(ReferenceEquals(data[0], _escape.Data![0]) || !data[0].Equals(_escape.Data[0]))
            throw new InvalidOperationException("Reagent data not cloned");
    }
}
