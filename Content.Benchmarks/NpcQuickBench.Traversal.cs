// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.Pathfinding;
using Content.Server.NPC.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Dynamics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Content.Benchmarks;

public static partial class NpcQuickBench
{
    [StructLayout(LayoutKind.Sequential)]
    private struct BenchClock
    {
        public long Sec;
        public long Nanos;
    }

    [DllImport("libc", EntryPoint = "clock_gettime")]
    private static extern int ReadBenchClock(int clock, out BenchClock value);

    private static long ReadNanos(int id)
    {
        if (ReadBenchClock(id, out var v) != 0)
            throw new InvalidOperationException("clock");
        return v.Sec * 1000000000L + v.Nanos;
    }

    private static void RunTraversalStudy(string map, IEntityManager entities, IGameTiming timing,
        AnchorSet anchors, List<EntityUid> spawned, SteeringAccess steeringAccess)
    {
        CheckTraversal();
        var steering = entities.System<NPCSteeringSystem>();
        var npc = entities.System<NPCSystem>();
        var path = entities.System<PathfindingSystem>();
        var lookup = entities.System<EntityLookupSystem>();
        var counters = new PhysicsQuickBench.NativeCompareCounters(
            entities.System<SharedBroadphaseSystem>(), entities.System<SharedPhysicsSystem>());
        var nearby = new HashSet<EntityUid>();
        var nearbyCount = 0;
        if (spawned.Count < DefaultStressSteerers)
            throw new InvalidOperationException("Not enough steerers for stress comparison");

        static void Mode(int mode)
        {
            B2DynamicTree<FixtureProxy>.BenchMode = mode;
            B2DynamicTree<(EntityUid, FixturesComponent, MapGridComponent)>.BenchMode = mode;
        }

        void Measure(string label, Action before, Action run, Func<int> work, Action after)
        {
            const int blocks = 40;
            const int size = 16;
            var values = new[] {new List<double>(), new List<double>()};
            var units = new long[2];
            var alloc = new long[2];
            var means = new double[2, blocks];
            var costs = new double[2, blocks];
            var maincosts = new double[2, blocks];
            var rounds = Enumerable.Range(0, blocks).Select(i => i % 2).ToArray();
            new System.Random(DefaultSeed).Shuffle<int>(rounds.AsSpan());

            void Sample(int mode, int block)
            {
                before();
                Mode(mode);
                var startAlloc = GC.GetAllocatedBytesForCurrentThread();
                var cpu = ReadNanos(2);
                var thread = ReadNanos(3);
                var start = Stopwatch.GetTimestamp();
                run();
                var elapsed = Stopwatch.GetTimestamp() - start;
                var runThread = ReadNanos(3) - thread;
                var runCpu = ReadNanos(2) - cpu;
                var allocated = GC.GetAllocatedBytesForCurrentThread() - startAlloc;
                Mode(0);
                if (block >= 0)
                {
                    values[mode].Add(TicksToUs(elapsed));
                    units[mode] += work();
                    costs[mode, block] += runCpu / (2000.0 * size);
                    maincosts[mode, block] += runThread / (2000.0 * size);
                    alloc[mode] += allocated;
                    means[mode, block] += TicksToUs(elapsed) / (2 * size);
                }
                after();
            }

            // Advance the tick even in the frozen range probe, so the normal static-tree
            // stability and cooldown windows can expire and tiered JIT can settle.
            var warm = label == "range" ? 6400 : 3200;
            for (var i = 0; i < warm; i++)
                Sample(i % 2, -1);
            Console.WriteLine($"WARM map={map} scenario={label} iters={warm} native={counters.GetBpLong("NativeSingleQueries")} deferred={counters.GetBpLong("DeferredRebuilds")} rebuilds={counters.GetBpLong("Rebuilds")}");
            var fixtures = B2DynamicTree<FixtureProxy>.BenchChecks;
            var grids = B2DynamicTree<(EntityUid, FixturesComponent, MapGridComponent)>.BenchChecks;
            for (var i = 0; i < 64; i++)
                Sample(2, -1);
            var verified = B2DynamicTree<FixtureProxy>.BenchChecks - fixtures;
            Console.WriteLine($"ORDER map={map} scenario={label} fixtures={verified} grids={B2DynamicTree<(EntityUid, FixturesComponent, MapGridComponent)>.BenchChecks-grids}");
            if (verified <= 0 || B2DynamicTree<(EntityUid, FixturesComponent, MapGridComponent)>.BenchChecks == grids)
                throw new InvalidOperationException("Expected both grid and fixture queries during comparison");
            for (var i = 0; i < 768; i++)
                Sample(i % 2, -1);
            counters.Reset();
            for (var block = 0; block < blocks; block++)
            {
                var orientation = rounds[block];
                for (var slot = 0; slot < 4; slot++)
                {
                    var mode = slot is 0 or 3 ? orientation : 1 - orientation;
                    for (var tick = 0; tick < size; tick++)
                        Sample(mode, block);
                }
            }

            for (var mode = 0; mode < 2; mode++)
            {
                var sorted = values[mode].Order().ToArray();
                var n = sorted.Length;
                Console.WriteLine($"TREE map={map} scenario={label} mode={mode} n={n} work={units[mode]/(double)n:F3} mean={sorted.Average():F3} p50={Percentile(sorted,0.5):F3} p95={Percentile(sorted,0.95):F3} p99={Percentile(sorted,0.99):F3} alloc={alloc[mode]/(double)n:F2}");
                Console.WriteLine($"BLOCKS map={map} scenario={label} mode={mode} us={string.Join(',', Enumerable.Range(0,blocks).Select(i => means[mode,i].ToString("F4", System.Globalization.CultureInfo.InvariantCulture)))}");
                Console.WriteLine($"CPUALL map={map} scenario={label} mode={mode} us={string.Join(',', Enumerable.Range(0,blocks).Select(i => costs[mode,i].ToString("F4", System.Globalization.CultureInfo.InvariantCulture)))}");
                Console.WriteLine($"CPUMAIN map={map} scenario={label} mode={mode} us={string.Join(',', Enumerable.Range(0,blocks).Select(i => maincosts[mode,i].ToString("F4", System.Globalization.CultureInfo.InvariantCulture)))}");
            }

            var native = counters.GetBpLong("NativeSingleQueries");
            var fallback = counters.GetBpLong("Fallbacks");
            Console.WriteLine($"BLOOD map={map} scenario={label} native={native} fallback={fallback}");
            if (native <= 0 || fallback != 0)
                throw new InvalidOperationException("Blood broadphase did not run cleanly");
        }

        void RangeQueries()
        {
            nearbyCount = 0;
            foreach (var uid in spawned)
            {
                nearby.Clear();
                lookup.GetEntitiesInRange(uid, 0.5f, nearby,
                    LookupFlags.Dynamic | LookupFlags.Static | LookupFlags.Approximate);
                nearbyCount += nearby.Count;
            }
        }

        Measure("range", () => timing.CurTick = new GameTick(timing.CurTick.Value + 1),
            RangeQueries, () => nearbyCount, () => {});
        foreach (var count in new[] {DefaultSteadySteerers, DefaultStressSteerers})
        {
            var steerers = CreateSteerers(entities, steering, path, anchors, spawned, count);
            Console.WriteLine($"STEERERS map={map} requested={count} registered={steerers.Count}");
            Measure($"steer{count}", () =>
            {
                timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                RepairSteerers(entities, steering, steerers, timing.CurTime);
                if (count == DefaultSteadySteerers)
                    npc.Update(DefaultDt);
            }, () => steering.Update(DefaultDt), () => steeringAccess.GetActiveCount(steering), () => path.Update(DefaultDt));

            foreach (var steerer in steerers)
            {
                if (entities.HasComponent<NPCSteeringComponent>(steerer.Uid))
                    steering.Unregister(steerer.Uid);
            }
            for (var i = 0; i < 20; i++)
            {
                timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                path.Update(DefaultDt);
            }
        }
    }

    private static void CheckTraversal()
    {
        var rng = new System.Random(DefaultSeed);
        var tree = new B2DynamicTree<int>();
        var leaves = new List<DynamicTree.Proxy>();
        var count = 0;
        var callbacks = 0;
        Box2 NextBox()
        {
            var x = rng.Next(-30, 30);
            var y = rng.Next(-30, 30);
            return new Box2(x, y, x + 1, y + 1);
        }
        void Compare(Box2 query, int limit)
        {
            var expected = new List<DynamicTree.Proxy>();
            var observed = new List<DynamicTree.Proxy>();
            B2DynamicTree<int>.BenchMode = 0;
            tree.Query(ref expected, Collect, query);
            B2DynamicTree<int>.BenchMode = 1;
            tree.Query(ref observed, Collect, query);
            if (!expected.SequenceEqual(observed))
                throw new InvalidOperationException("Callback order changed");
            count++;
            callbacks += expected.Count;
            bool Collect(ref List<DynamicTree.Proxy> items, DynamicTree.Proxy proxy)
            {
                items.Add(proxy);
                return items.Count < limit;
            }
        }

        var all = new Box2(-100, -100, 100, 100);
        Compare(all, 1);
        for (var i = 0; i < 2048; i++)
        {
            leaves.Add(tree.CreateProxy(NextBox(), uint.MaxValue, i));
            if (i < 8 || i % 128 == 0)
                Compare(all, int.MaxValue);
        }
        for (var i = 0; i < 2048; i++)
        {
            var idx = rng.Next(leaves.Count);
            var proxy = leaves[idx];
            if (i % 8 == 0)
            {
                tree.DestroyProxy(proxy);
                leaves.RemoveAt(idx);
            }
            else
            {
                var box = NextBox();
                tree.MoveProxy(proxy, box);
                if (i % 5 == 0)
                    tree.EnlargeProxy(proxy, box.Enlarged(0.25f));
            }
            if (i % 256 == 0)
                tree.Rebuild(true);
            Compare(NextBox().Enlarged(2f), int.MaxValue);
            Compare(all, i % 16 + 1);
        }
        Compare(all, int.MaxValue);
        B2DynamicTree<int>.BenchMode = 0;
        Console.WriteLine($"SYNTHETIC orderedQueries={count} callbacks={callbacks} remaining={leaves.Count}");
    }
}
