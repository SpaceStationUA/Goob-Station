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
                    var spawns = em.AllComponentsList<Content.Shared.Warps.WarpPointComponent>().OrderBy(s => s.Component.Location).Select(s => em.GetComponent<TransformComponent>(s.Uid).Coordinates).ToArray();
                    var people = Enumerable.Range(0, 80).Select(i => em.SpawnEntity("MobHuman", spawns[i%spawns.Length])).ToArray();
                    var metadata=em.System<MetaDataSystem>();
                    for (int i=0;i<people.Length;i+=10) metadata.SetEntityPaused(people[i],true);
                    var offers = em.System<Content.Pirate.Server.OfferItem.OfferItemSystem>();
                    var ssd = em.System<Content.Shared.SSDIndicator.SSDIndicatorSystem>();
                    var drain = em.System<Content.Shared.Fluids.EntitySystems.DrainSystem>();
                    var syringe = em.System<Content.Server.Chemistry.EntitySystems.SolutionInjectWhileEmbeddedSystem>();
                    var voice = em.System<Content.Server.Vocalization.Systems.VocalizationSystem>();
                    var spatter = em.System<Content.Goobstation.Server.Splatter.BleedingSplatterSystem>();
                    void Compare(string label, int n, Action<float> control, Action<float> candidate, float dt=.02f)
                    {
                        Console.WriteLine($"SIZE map={map} name={label} count={n}");
                        foreach(var old in new[] {true,false,false,true,false,true,true,false})
                        {
                            var fn = old ? control : candidate;
                            Measure(label, old ? "legacy" : "fast", 28, () => {fn(dt); return n;});
                        }
                    }
                    var givers=em.AllComponentsList<Content.Pirate.Shared.OfferItem.OfferItemComponent>().ToArray();
                    Compare("OfferIdle", givers.Length, offers.BenchOld, offers.Update);
                    Compare("OfferIdleLookup", givers.Length, offers.BenchOld, offers.BenchLookup);
                    Compare("SSD", em.Count<Content.Shared.SSDIndicator.SSDIndicatorComponent>(),ssd.BenchOld,ssd.Update);
                    Compare("Drain", em.Count<Content.Shared.Fluids.Components.DrainComponent>(),drain.BenchOld,drain.Update);
                    Compare("Injector",em.Count<Content.Server.Chemistry.Components.SolutionInjectWhileEmbeddedComponent>(),syringe.BenchOld,syringe.Update);
                    Compare("Voice",em.Count<Content.Server.Vocalization.Components.VocalizerComponent>(),voice.BenchOld,voice.Update);
                    Compare("SpatterDue",em.Count<Content.Shared.Body.Components.BloodstreamComponent>(),spatter.BenchOld,spatter.Update,.10f);
                    var alerts=em.System<Content.Shared.Alert.AlertsSystem>();
                    var rec = typeof(Content.Pirate.Shared.OfferItem.OfferItemComponent).GetField("IsInReceiveMode")!;
                    foreach(var e in givers)rec.SetValue(e.Component,true);
                    Compare("OfferActive",givers.Length,offers.BenchOld,offers.Update);
                    Compare("OfferActiveLookup",givers.Length,offers.BenchOld,offers.BenchLookup);
                    var got=givers.Count(e=>alerts.IsShowingAlert(e.Uid,"Offer"));
                    foreach(var e in givers)rec.SetValue(e.Component,false);
                    offers.Update(.02f);
                    var left=givers.Count(e=>alerts.IsShowingAlert(e.Uid,"Offer"));
                    Console.WriteLine($"CLEARED map={map} shown={got} left={left}");
                    if (got==0 || left!=0)throw new InvalidOperationException("Stale alerts");
                    Compare("OfferAfter",givers.Length,offers.BenchOld,offers.Update);
                    Compare("OfferAfterLookup",givers.Length,offers.BenchOld,offers.BenchLookup);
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
