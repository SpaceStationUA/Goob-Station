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
                    void Phase(string tag)
                    {
                        var bats = em.AllComponentsList<BatteryComponent>();
                        var moving = bats.Count(e => e.Component.ChargeRate != 0f);
                        var active = bats.Count(e => e.Component.ChargeRate > 0f && e.Component.State != BatteryState.Full
                            || e.Component.ChargeRate < 0f && e.Component.State != BatteryState.Empty);
                        Console.WriteLine($"LIVE {map} {tag} meta={em.Count<MetaDataComponent>()} items={em.Count<ItemComponent>()} batteries={bats.Count} moving={moving} active={active}");
                        int Base() { system.BaselineUpdate(1f/45); return 1; }
                        int Filter() { system.FilteredUpdate(1f/45); return 1; }
                        int Set() { system.Update(1f/45); return 1; }
                        var reps = active > 500 ? 6 : 36;
                        for (var pass = 0; pass < 2; ++pass)
                        {
                            Measure(tag, "baseline", reps, Base);
                            Measure(tag, "filtered", reps, Filter);
                            Measure(tag, "tracked", reps, Set);
                            Measure(tag, "tracked", reps, Set);
                            Measure(tag, "filtered", reps, Filter);
                            Measure(tag, "baseline", reps, Base);
                        }
                    }
                    Phase("station");
                    var cells = new EntityUid[3000];
                    for (var i = 0; i < cells.Length; ++i)
                    {
                        var uid = cells[i] = em.SpawnEntity(null, MapCoordinates.Nullspace);
                        em.AddComponent<BatteryComponent>(uid);
                        system.SetMaxCharge(uid, 10000);
                        system.SetCharge(uid, 5000);
                    }
                    void Enable(int i)
                    {
                        var recharger = em.AddComponent<BatterySelfRechargerComponent>(cells[i]);
                        recharger.NextAutoRecharge = null;
                        recharger.AutoRechargeRate = i % 2 == 0 ? 1 : -1;
                        system.RefreshChargeRate(cells[i]);
                    }
                    for (var i=0;i<100;i++) Enable(i);
                    Phase("mixed");
                    for (var i=100;i<cells.Length;i++) Enable(i);
                    Phase("dense");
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
