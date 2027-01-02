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
                    void Phase(string tag)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                        var bats = em.AllComponentsList<BatteryComponent>();
                        var moving = bats.Count(e => e.Component.ChargeRate != 0f);
                        var active = bats.Count(e => e.Component.ChargeRate > 0f && e.Component.State != BatteryState.Full
                            || e.Component.ChargeRate < 0f && e.Component.State != BatteryState.Empty);
                        Console.WriteLine($"LIVE {map} {tag} meta={em.Count<MetaDataComponent>()} items={em.Count<ItemComponent>()} batteries={bats.Count()} moving={moving} active={active}");
                        Measure(tag, "Battery.Update", 32, () => { system.BaselineUpdate(1f / 45); return 1; });
                        Measure(tag, "Battery", 24, Scan<BatteryComponent>);
                        Measure(tag, "Item", 4, Scan<ItemComponent>);
                        Measure(tag, "Transform", 1, Scan<TransformComponent>);
                    }
                    foreach (var name in dicts.OrderBy(i=>i.Key.Name))
                    {
                        if (name.Value.Count!=0)
                            Console.WriteLine($"TYPES {map} {name.Key.Name} {name.Value.Count}");
                    }
                    var cam = em.System<Content.Shared._ES.Camera.ESScreenshakeSystem>();
                    var mag = em.System<Content.Server.Xenoarchaeology.Artifact.XAT.XATMagnetSystem>();
                    var damage = em.System<Content.Shared.Damage.Systems.PassiveDamageSystem>();
                    damage.Update(.02f);
                    void Compare(string label, int reps, Action action, Action<bool> set)
                    {
                        foreach (var legacy in new[] {true, false, false, true})
                        {
                            set(legacy);
                            Measure(label, legacy ? "legacy" : "fast", reps, () => {action();return 1;});
                        }
                        set(false);
                    }
                    Compare("idleEye", 24, () => cam.Update(.02f), old=>Content.Shared._ES.Camera.ESScreenshakeSystem.BenchOld=old);
                    Compare("damage", 24, () => damage.Update(.02f), old=>Content.Shared.Damage.Systems.PassiveDamageSystem.BenchOld=old);
                    Compare("magnet", 12, () => mag.Update(.02f), old=>Content.Server.Xenoarchaeology.Artifact.XAT.XATMagnetSystem.BenchOld=old);
                    var eyes = em.AllComponentsList<EyeComponent>().Take(60).ToArray();
                    foreach (var (uid,eye) in eyes)
                    {
                        var shake = em.EnsureComponent<Content.Shared._ES.Camera.ESScreenshakeComponent>(uid);
                        for (int i=0;i<3;i++) shake.Commands.Add(new(null,null,TimeSpan.Zero,TimeSpan.FromHours(1+i)));
                    }
                    Console.WriteLine($"CAMERA active={eyes.Length}");
                    Compare("activeEye", 24, () => cam.Update(.02f), old=>Content.Shared._ES.Camera.ESScreenshakeSystem.BenchOld=old);
                    var boots = em.AllComponentsList<Content.Shared.Clothing.MagbootsComponent>().Where(e=>em.HasComponent<Content.Shared.Item.ItemToggle.Components.ItemToggleComponent>(e.Uid)).ToArray();
                    Console.WriteLine($"MAGNET boots={boots.Length} active={boots.Count(e=>em.GetComponent<Content.Shared.Item.ItemToggle.Components.ItemToggleComponent>(e.Uid).Activated)}");
                    if (boots.Length != 0)
                    {
                        var toggle = em.GetComponent<Content.Shared.Item.ItemToggle.Components.ItemToggleComponent>(boots[^1].Uid);
                        typeof(Content.Shared.Item.ItemToggle.Components.ItemToggleComponent).GetField("Activated")!.SetValue(toggle,true);
                        Compare("magnetActive", 12, () => mag.Update(.02f), old=>Content.Server.Xenoarchaeology.Artifact.XAT.XATMagnetSystem.BenchOld=old);
                    }
                    Phase("fresh");
                    for(var cycle=0; cycle<2; ++cycle)
                    {
                    var spike = new EntityUid[100000];
                    for (var i = 0; i < spike.Length; ++i)
                    {
                        var uid = spike[i] = em.SpawnEntity(null, MapCoordinates.Nullspace);
                        if (i < 15000)
                            em.AddComponent<ItemComponent>(uid);
                        if (i < 2500)
                            em.AddComponent<BatteryComponent>(uid);
                    }
                    foreach (var id in spike)
                        em.DeleteEntity(id);
                    Phase("after");
                    var before = Stopwatch.GetTimestamp();
                    foreach (var type in new[] { typeof(BatteryComponent), typeof(ItemComponent), typeof(TransformComponent), typeof(MetaDataComponent) })
                        dicts[type].TrimExcess();
                    Console.WriteLine($"COMPACT_MS {Stopwatch.GetElapsedTime(before).TotalMilliseconds:F3}");
                    Phase("compacted");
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
