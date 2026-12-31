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
using Robust.Shared.Physics.BroadPhase;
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
        CheckTraversal(entities, spawned);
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
            SharedMapSystem.BenchMode = mode;
        }

        void Measure(string label, Action before, Action run, Func<int> work, Action after)
        {
            const int blocks = 56;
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

    private static void CheckTraversal(IEntityManager entities, List<EntityUid> spawned)
    {
        var transforms = entities.System<SharedTransformSystem>();
        var maps = entities.System<SharedMapSystem>();
        var lookup = entities.System<EntityLookupSystem>();
        var count = 0;
        foreach (var uid in spawned)
        {
            var pos = transforms.GetMapCoordinates(uid);
            foreach (var range in new[] { 0.01f, 0.5f, 4f, 20f, 35f })
            {
                var bounds = Box2.CenteredAround(pos.Position, new System.Numerics.Vector2(range));
                foreach (var include in new[] { true, false })
                foreach (var approx in new[] { true, false })
                foreach (var limit in new[] { 1, 2, int.MaxValue })
                {
                    (List<EntityUid> results, int visits) Run(int mode)
                    {
                        SharedMapSystem.BenchMode = mode;
                        var state = (results: new List<EntityUid>(), visits: 0);
                        maps.FindGridsIntersecting(pos.MapId, bounds, ref state,
                            (EntityUid grid, MapGridComponent _, ref (List<EntityUid> results, int visits) st) =>
                            {
                                st.results.Add(grid);
                                return ++st.visits < limit;
                            }, approx: approx, includeMap: include);
                        return state;
                    }
                    var a = Run(0);
                    var b = Run(1);
                    if (a.visits != b.visits || !a.results.SequenceEqual(b.results))
                        throw new InvalidOperationException("Grid callback order or state changed");
                    count++;
                }

                SharedMapSystem.BenchMode = 0;
                var old = lookup.GetEntitiesInRange(uid, range, LookupFlags.Dynamic | LookupFlags.Static | LookupFlags.Approximate);
                SharedMapSystem.BenchMode = 1;
                var now = lookup.GetEntitiesInRange(uid, range, LookupFlags.Dynamic | LookupFlags.Static | LookupFlags.Approximate);
                if (!old.SequenceEqual(now))
                    throw new InvalidOperationException("Range query changed");
            }
        }
        SharedMapSystem.BenchMode = 0;
        Console.WriteLine($"SYNTHETIC orderedQueries={count}");
    }
}
