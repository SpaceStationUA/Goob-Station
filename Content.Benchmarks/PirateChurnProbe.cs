// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Content.IntegrationTests;
using Content.Server.Power.EntitySystems;
using Content.Shared.Item;
using Content.Shared.Power.Components;
using Robust.Shared;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Utility;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Content.Benchmarks;

public static class PirateChurnProbe
{
    public static async Task RunAsync(string map)
    {
        ProgramShared.PathOffset = "";
        PoolManager.Startup();
        try
        {
            var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true },
                testContext: new ExternalTestContext("EcsChurn", StreamWriter.Null));
            try
            {
                await pair.Server.WaitPost(() =>
                {
                    var em = pair.Server.ResolveDependency<IEntityManager>();
                    pair.Server.ResolveDependency<IRobustRandom>().SetSeed(42);
                    var opts = DeserializationOptions.Default with { InitializeMaps = true };
                    if (!em.System<MapLoaderSystem>().TryLoadMap(new ResPath($"Maps/_Goobstation/{map}.yml"), out _, out _, opts))
                        throw new InvalidOperationException("Map load failed");
                    var system = em.System<BatterySystem>();
                    var dicts = (IReadOnlyDictionary<Type, Dictionary<EntityUid, IComponent>>) typeof(EntityManager)
                        .GetField("_entTraitDict", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(em)!;
                    int Scan<T>() where T : IComponent
                    {
                        var q = em.EntityQueryEnumerator<T>();
                        var count = 0;
                        while (q.MoveNext(out _, out _))
                            ++count;
                        return count;
                    }
                    void Measure(string phase, string label, int reps, Func<int> run)
                    {
                        var count = run();
                        for (var i = 0; i < 40 * reps; i++)
                            run();
                        var dt = new double[160];
                        var proc = Process.GetCurrentProcess();
                        var cpu = proc.TotalProcessorTime;
                        var alloc = GC.GetAllocatedBytesForCurrentThread();
                        for (var i = 0; i < dt.Length; i++)
                        {
                            var start = Stopwatch.GetTimestamp();
                            for (var j = 0; j < reps; j++)
                                if (run() != count)
                                    throw new InvalidOperationException("unstable enumeration");
                            dt[i] = (Stopwatch.GetTimestamp() - start) * 1e6 / (Stopwatch.Frequency * reps);
                        }
                        var bytes = GC.GetAllocatedBytesForCurrentThread() - alloc;
                        var cpuUs = (proc.TotalProcessorTime - cpu).TotalMilliseconds * 1000 / (dt.Length * reps);
                        Array.Sort(dt);
                        Console.WriteLine($"ECS {map} {phase} {label} count={count} mean={dt.Average():F2} p50={dt[79]:F2} p95={dt[151]:F2} p99={dt[158]:F2} cpu_us={cpuUs:F2} B={bytes/(dt.Length*reps)}");
                        proc.Dispose();
                    }
                    var alarms=em.System<Content.Server.Atmos.Monitor.Systems.AtmosAlertsComputerSystem>();
                    var grids = alarms.BenchGrids();
                    if (grids.Length==0) throw new InvalidOperationException("no consoles");
                    alarms.CheckParity(grids);
                    foreach (var legacy in new[] {true, false, false, true})
                    {
                        Content.Server.Atmos.Monitor.Systems.AtmosAlertsComputerSystem.LegacyAlarms = legacy;
                        Measure("closedConsole",legacy?"legacy":"fast",2,()=>{alarms.Update(1f); return grids.Length;});
                        Measure("openData",legacy?"legacy":"fast",2,()=>alarms.ReadAll(grids,legacy));
                        alarms.CheckParity(grids);
                    }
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
