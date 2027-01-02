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
                    var spawns = em.AllComponentsList<Content.Shared.Warps.WarpPointComponent>().OrderBy(s => s.Component.Location).Select(s => em.GetComponent<TransformComponent>(s.Uid).Coordinates).ToArray();
                    var people = Enumerable.Range(0, 80).Select(i => em.SpawnEntity("MobHuman", spawns[i%spawns.Length])).ToArray();
                    var metadata=em.System<MetaDataSystem>();
                    for (int i=0;i<people.Length;i+=10) metadata.SetEntityPaused(people[i],true);
                    void Compare(string label, EntitySystem candidate, Action<bool> select)
                    {
                        foreach (var legacy in new[] {true, false, false, true})
                        {
                            select(legacy);
                            Measure(label, legacy ? "legacy" : "fast", 14, () => {candidate.Update(.02f);return 1;});
                        }
                        select(false);
                    }
                    Compare("MetabolizerSystem", em.System<Content.Server.Body.Systems.MetabolizerSystem>(), old=>Content.Server.Body.Systems.MetabolizerSystem.BaselineTimers=old);
                    Compare("RespiratorSystem", em.System<Content.Server.Body.Systems.RespiratorSystem>(), old=>Content.Server.Body.Systems.RespiratorSystem.BaselineTimers=old);
                    Compare("ThermalRegulatorSystem", em.System<Content.Server.Body.Systems.ThermalRegulatorSystem>(), old=>Content.Server.Body.Systems.ThermalRegulatorSystem.BaselineTimers=old);
                    Compare("EmitSoundSystem", em.System<Content.Server.Sound.EmitSoundSystem>(), old=>Content.Server.Sound.EmitSoundSystem.BaselineTimers=old);
                    Compare("XATMagnetSystem", em.System<Content.Server.Xenoarchaeology.Artifact.XAT.XATMagnetSystem>(), old=>Content.Server.Xenoarchaeology.Artifact.XAT.XATMagnetSystem.BaselineTimers=old);
                    Compare("SharedBloodstreamSystem", em.System<Content.Server.Body.Systems.BloodstreamSystem>(), old=>Content.Shared.Body.Systems.SharedBloodstreamSystem.BaselineTimers=old);
                    Compare("StomachSystem", em.System<Content.Shared.Body.Systems.StomachSystem>(), old=>Content.Shared.Body.Systems.StomachSystem.BaselineTimers=old);
                    Compare("PassiveDamageSystem", em.System<Content.Shared.Damage.Systems.PassiveDamageSystem>(), old=>Content.Shared.Damage.Systems.PassiveDamageSystem.BaselineTimers=old);
                    Compare("PainSystem", em.System<Content.Shared._Shitmed.Medical.Surgery.Pain.Systems.PainSystem>(), old=>Content.Shared._Shitmed.Medical.Surgery.Pain.Systems.PainSystem.BaselineTimers=old);
                    Compare("WoundSystem", em.System<Content.Shared._Shitmed.Medical.Surgery.Wounds.Systems.WoundSystem>(), old=>Content.Shared._Shitmed.Medical.Surgery.Wounds.Systems.WoundSystem.BaselineTimers=old);
                    var boots = em.AllComponentsList<Content.Shared.Clothing.MagbootsComponent>().Where(e=>em.HasComponent<Content.Shared.Item.ItemToggle.Components.ItemToggleComponent>(e.Uid)).ToArray();
                    if (boots.Length != 0)
                    {
                        var toggle = em.GetComponent<Content.Shared.Item.ItemToggle.Components.ItemToggleComponent>(boots[^1].Uid);
                        typeof(Content.Shared.Item.ItemToggle.Components.ItemToggleComponent).GetField("Activated")!.SetValue(toggle,true);
                        Compare("MagnetOn", em.System<Content.Server.Xenoarchaeology.Artifact.XAT.XATMagnetSystem>(),old=>Content.Server.Xenoarchaeology.Artifact.XAT.XATMagnetSystem.BaselineTimers=old);
                        typeof(Content.Shared.Item.ItemToggle.Components.ItemToggleComponent).GetField("Activated")!.SetValue(toggle,false);
                        Compare("MagnetOff", em.System<Content.Server.Xenoarchaeology.Artifact.XAT.XATMagnetSystem>(),old=>Content.Server.Xenoarchaeology.Artifact.XAT.XATMagnetSystem.BaselineTimers=old);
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
