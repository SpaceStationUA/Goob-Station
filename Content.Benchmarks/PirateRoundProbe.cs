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
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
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
                    for (var i = 0; i < 120; ++i)
                        em.SpawnEntity("MobHuman", pos[i % pos.Length]);
                });
                await server.WaitRunTicks(1200);
                const int iters = 2000;
                Console.WriteLine($"SIM {map} tickrate={server.Timing.TickRate} gc_server={GCSettings.IsServerGC} DATAS={Environment.GetEnvironmentVariable("DOTNET_GCDynamicAdaptationMode")} count={em.Count<MetaDataComponent>()} cpu={Environment.ProcessorCount}");
                var measurements = new double[iters];
                using var process = Process.GetCurrentProcess();
                var cpu = process.TotalProcessorTime;
                var allocated = GC.GetTotalAllocatedBytes(true);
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
                var alloc = GC.GetTotalAllocatedBytes(true) - allocated;
                Array.Sort(measurements);
                Console.WriteLine($"TICK {map} avg={measurements.Average():F3} p50={measurements[999]:F3} p95={measurements[1899]:F3} p99={measurements[1979]:F3} cpu={cpuMs/iters:F3} bytes={alloc/iters} pauses_ms={gcMs:F2} gen0={GC.CollectionCount(0)-cycles} gen2={GC.CollectionCount(2)-gen2}");
                // Measure an isolated burst, outside the timed simulation above.
                await server.WaitPost(() =>
                {
                    var organs=em.AllComponentsList<MetabolizerComponent>().Select(t=>t.Component).ToArray();
                    var metabolism=em.System<MetabolizerSystem>();
                    var now=server.Timing.CurTime;
                    void Due()
                    {
                        foreach(var o in organs) o.NextUpdate=now;
                    }
                    for(int i=0;i<120;i++)
                    {
                        Due();
                        metabolism.Update(0f);
                    }
                    var sample=new double[600];
                    var startCpu=process.TotalProcessorTime;
                    var alloc0=GC.GetAllocatedBytesForCurrentThread();
                    for(int i=0;i<sample.Length;i++)
                    {
                        Due();
                        var start=Stopwatch.GetTimestamp();
                        metabolism.Update(0f);
                        sample[i]=Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                    }
                    var bytes=GC.GetAllocatedBytesForCurrentThread()-alloc0;
                    var cpuTime=process.TotalProcessorTime-startCpu;
                    Array.Sort(sample);
                    Console.WriteLine($"BURST build={build} organs={organs.Length} advanced={organs.Count(o=>o.NextUpdate>now)} n={sample.Length} us={sample.Average():F2} p50={sample[299]:F2} p95={sample[569]:F2} p99={sample[593]:F2} cpu={cpuTime.TotalMicroseconds/sample.Length:F2} bytes={bytes/sample.Length}");
                });
            }
            finally
            {
                await pair.DisposeAsync();
            }
        }
        finally
        {
            PoolManager.Shutdown();
        }
    }

}
