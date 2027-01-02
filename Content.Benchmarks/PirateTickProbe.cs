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

public static class PirateTickProbe
{
    private sealed class Row
    {
        public long Bytes;
        public long Ticks;
        public int Count;
        public readonly double[] Times = new double[2048];
    }

    public static async Task RunAsync(string map)
    {
        ProgramShared.PathOffset = "";
        PoolManager.Startup();
        try
        {
            var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true },
                testContext: new ExternalTestContext("PirateTick", StreamWriter.Null));
            try
            {
                var legacy = Environment.GetEnvironmentVariable("PROBE_LEGACY") == "1";
                Content.Server.Body.Systems.MetabolizerSystem.BaselineTimers = legacy;
                Content.Server.Body.Systems.RespiratorSystem.BaselineTimers = legacy;
                Content.Server.Body.Systems.ThermalRegulatorSystem.BaselineTimers = legacy;
                Content.Server.Sound.EmitSoundSystem.BaselineTimers = legacy;
                Content.Server.Xenoarchaeology.Artifact.XAT.XATMagnetSystem.BaselineTimers = legacy;
                Content.Shared.Body.Systems.SharedBloodstreamSystem.BaselineTimers = legacy;
                Content.Shared.Body.Systems.StomachSystem.BaselineTimers = legacy;
                Content.Shared.Damage.Systems.PassiveDamageSystem.BaselineTimers = legacy;
                Content.Shared._Shitmed.Medical.Surgery.Pain.Systems.PainSystem.BaselineTimers = legacy;
                Content.Shared._Shitmed.Medical.Surgery.Wounds.Systems.WoundSystem.BaselineTimers = legacy;
                Console.WriteLine($"SCENE legacy={legacy}");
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
                Console.WriteLine($"END live={em.Count<MetaDataComponent>()} respirators={em.Count<Content.Server.Body.Components.RespiratorComponent>()} stomachs={em.Count<Content.Shared.Body.Components.StomachComponent>()}");
                var selected = rows.OrderByDescending(x => x.Value.Ticks).Take(30).Concat(rows.OrderByDescending(x => x.Value.Bytes).Take(15)).Concat(rows.Where(x=>x.Key is "MetabolizerSystem" or "RespiratorSystem" or "ThermalRegulatorSystem" or "EmitSoundSystem" or "XATMagnetSystem" or "BloodstreamSystem" or "StomachSystem" or "PassiveDamageSystem" or "PainSystem" or "WoundSystem")).DistinctBy(x => x.Key);
                foreach (var (name,row) in selected)
                {
                    var vals = row.Times.Take(row.Count).Order().ToArray();
                    if (vals.Length == 0) continue;
                    Console.WriteLine($"PROFILE {name} count={row.Count} us={row.Ticks * 1e6 / Stopwatch.Frequency / iters:F2} p95={vals[(int)(0.95*vals.Length)]:F2} p99={vals[(int)(0.99*vals.Length)]:F2} max={vals[^1]:F2} B={row.Bytes/iters}");
                }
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
}
