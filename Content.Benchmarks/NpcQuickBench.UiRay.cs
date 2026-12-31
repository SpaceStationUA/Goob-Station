// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Content.Shared.Holopad;
using Content.Shared.Interaction;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.BroadPhase;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Content.Benchmarks;

public static partial class NpcQuickBench
{
    private struct LinuxTime
    {
        public long Seconds;
        public long Nanoseconds;
    }

    [DllImport("libc", EntryPoint = "clock_gettime")]
    private static extern int GetCpuTime(int id, out LinuxTime time);

    private static long CpuNs(int id)
    {
        if (GetCpuTime(id, out var time) != 0)
            throw new InvalidOperationException("clock_gettime unavailable");
        return time.Seconds * 1_000_000_000 + time.Nanoseconds;
    }

    private static void RunUiRay(string map, IEntityManager entities, AnchorSet anchors, IGameTiming timing)
    {
        var ui = entities.System<SharedUserInterfaceSystem>();
        var interaction = entities.System<SharedInteractionSystem>();
        var transform = entities.System<SharedTransformSystem>();
        var physics = entities.System<SharedPhysicsSystem>();
        var opened = new List<(EntityUid Ui, EntityUid User)>();
        var blocked = new List<(EntityUid Ui, EntityUid User)>();
        const float dt = 1f/45f;
        const HolopadUiKey key = HolopadUiKey.InteractionWindow;
        var fixtures = 0;
        var targets = new List<EntityUid>();
        for (var i = 0; i < anchors.Coords.Count && opened.Count < 24; i++)
        {
            var coord = anchors.Coords[i];
            var user = entities.SpawnAttachedTo("MobHuman", coord);
            var angle = 0.54f + i * 2.39f;
            var direction = opened.Count > 0 && i % 5 == 4 ? Vector2.UnitY : new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            var destination = new EntityCoordinates(coord.EntityId, coord.Position + direction * 1.38f);
            var crate = i % 3 == 1;
            var target = entities.SpawnAttachedTo(crate ? "CrateGeneric" : null, destination);
            targets.Add(target);
            var pair = (Ui:target, User:user);
            var available = interaction.InRangeAndAccessible(user, target, 2f);
            ui.SetUi(target, key, new InterfaceData("HolopadBoundUserInterface", 2f, available));
            if (!available)
            {
                blocked.Add(pair);
                continue;
            }

            if (ui.TryOpenUi(target, key, user))
            {
                if (crate)
                    fixtures++;
                opened.Add(pair);
            }
        }

        if (opened.Count != 24)
            throw new InvalidOperationException($"Insufficient UI pairs: {opened.Count}/24");

        // Normal application side for direct ray range checks. Compare every predicate call and the exact hit order.
        CompareRayResults(map, anchors, transform, physics);
        foreach (var item in opened)
            ui.CloseUi(item.Ui, key, item.User);

        var anchor = anchors.Coords[0];
        var far = entities.SpawnAttachedTo(null, new EntityCoordinates(anchor.EntityId, anchor.Position + new Vector2(8, 5)));
        ui.SetUi(far, key, new InterfaceData("HolopadBoundUserInterface", 2f, false));
        blocked.Add((far, opened[0].User));
        var candidates = opened.Concat(blocked).ToArray();
        bool[] CheckUi(int mode)
        {
            DynamicTreeBroadPhase.BenchMode = mode;
            foreach (var pair in candidates)
                if (!ui.TryOpenUi(pair.Ui, key, pair.User))
                    throw new InvalidOperationException("Unable to open a UI during parity check");
            ui.Update(dt);
            return candidates.Select(p => ui.IsUiOpen(p.Ui, key, p.User)).ToArray();
        }

        var orig = CheckUi(0);
        var candidate = CheckUi(1);
        if (!orig.SequenceEqual(candidate) || orig.Take(24).Any(v => !v) || orig.Skip(24).Any(v => v))
            throw new InvalidOperationException("UI range or closure parity failed");
        Console.WriteLine($"UI_PARITY map={map} kept={opened.Count} bodies={fixtures} closed={blocked.Count}");
        // Give both traversal methods and parallel dispatch time to reach their hot JIT tiers.
        var warmStart = Stopwatch.GetTimestamp();
        for (var i = 0; i < 30000; i++)
        {
            DynamicTreeBroadPhase.BenchMode = i % 2;
            timing.CurTick = new GameTick(timing.CurTick.Value + 1);
            ui.Update(dt);
        }
        Console.WriteLine($"UI_WARM map={map} updates=30000 ms={TicksToUs(Stopwatch.GetTimestamp()-warmStart)/1000:F1}");
        foreach (var item in opened)
            ui.CloseUi(item.Ui, key, item.User);

        var previous = 0;
        foreach (var count in new[] {1, 4, 12, 24})
        {
            DynamicTreeBroadPhase.BenchMode = 0;
            for (var i = previous; i < count; i++)
            {
                var item = opened[i];
                if (!ui.TryOpenUi(item.Ui, key, item.User))
                    throw new InvalidOperationException("Failed to reopen a valid UI");
            }
            previous = count;

            DynamicTreeBroadPhase.BenchRays = DynamicTreeBroadPhase.BenchClipped = 0;
            DynamicTreeBroadPhase.BenchMode = 2;
            ui.Update(dt);
            Console.WriteLine($"UI_EXERCISE map={map} users={count} trees={DynamicTreeBroadPhase.BenchRays} limited={DynamicTreeBroadPhase.BenchClipped}");
            if (DynamicTreeBroadPhase.BenchRays <= 0 || DynamicTreeBroadPhase.BenchClipped <= 0)
                throw new InvalidOperationException("Expected UI range checks in the limited traversal");

            void CheckStillOpen()
            {
                for (var i = 0; i < opened.Count; i++)
                {
                    var pair = opened[i];
                    if (ui.IsUiOpen(pair.Ui, key, pair.User) != (i < count))
                        throw new InvalidOperationException("UI set changed during timed workload");
                }
            }

            const int blocks = 32;
            const int size = 64;
            var orientation = Enumerable.Range(0, blocks).Select(i => i % 2).ToArray();
            new System.Random(DefaultSeed).Shuffle<int>(orientation.AsSpan());
            var wall = new[] {new List<double>(), new List<double>()};
            var wallBlocks = new double[2,blocks];
            var cpuBlocks = new double[2,blocks];
            var mainBlocks = new double[2,blocks];

            for (var i = 0; i < 3000; i++)
            {
                DynamicTreeBroadPhase.BenchMode = i % 2;
                timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                ui.Update(dt);
            }
            CheckStillOpen();
            for (var block = 0; block < blocks; block++)
            {
                for (var slot = 0; slot < 4; slot++)
                {
                    var mode = slot is 0 or 3 ? orientation[block] : 1 - orientation[block];
                    DynamicTreeBroadPhase.BenchMode = mode;
                    var samples = new double[size];
                    var processStart = CpuNs(2);
                    var mainStart = CpuNs(3);
                    for (var i = 0; i < size; i++)
                    {
                        timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                        var start = Stopwatch.GetTimestamp();
                        ui.Update(dt);
                        samples[i] = TicksToUs(Stopwatch.GetTimestamp() - start);
                    }
                    var mainNs = CpuNs(3) - mainStart;
                    var processNs = CpuNs(2) - processStart;
                    wall[mode].AddRange(samples);
                    wallBlocks[mode,block] += samples.Sum()/(2 * size);
                    cpuBlocks[mode,block] += processNs/(2_000.0 * size);
                    mainBlocks[mode,block] += mainNs/(2_000.0 * size);
                    CheckStillOpen();
                }
            }

            for (var mode = 0; mode < 2; mode++)
            {
                var sorted = wall[mode].Order().ToArray();
                string Print(double[,] data) => string.Join(',', Enumerable.Range(0,blocks).Select(i => data[mode,i].ToString("F5",CultureInfo.InvariantCulture)));
                Console.WriteLine($"UI_WALL map={map} users={count} mode={mode} n={sorted.Length} mean={sorted.Average():F3} p50={Percentile(sorted,.5):F3} p95={Percentile(sorted,.95):F3} p99={Percentile(sorted,.99):F3}");
                Console.WriteLine($"UI_BLOCK map={map} users={count} mode={mode} metric=wall us={Print(wallBlocks)}");
                Console.WriteLine($"UI_BLOCK map={map} users={count} mode={mode} metric=cpu us={Print(cpuBlocks)}");
                Console.WriteLine($"UI_BLOCK map={map} users={count} mode={mode} metric=main us={Print(mainBlocks)}");
            }
        }
        DynamicTreeBroadPhase.BenchMode = 0;
        foreach (var item in opened)
            ui.CloseUi(item.Ui, key, item.User);
        entities.DeleteEntity(far);
        foreach (var target in targets)
            entities.DeleteEntity(target);
    }

    private static void CompareRayResults(string map, AnchorSet anchors, SharedTransformSystem transform, SharedPhysicsSystem physics)
    {
        var cases = 0;
        var calls = 0;
        var allHits = 0;
        var endpoint = 0;
        var expectedPredicates = new List<EntityUid>();
        var actualPredicates = new List<EntityUid>();
        var lengths = new[] {0f, .01f, .5f, 1.25f, 1.8f, 2f, 4f, 8f, 32f, 50f};
        static int Bits(float value) => BitConverter.SingleToInt32Bits(value);

        for (var i = 0; i < 4096; i++)
        {
            var pos = transform.ToMapCoordinates(anchors.Coords[i%anchors.Coords.Count]);
            var angle = i * .237f;
            var dir = (i % 16) switch
            {
                0 => Vector2.UnitX,
                1 => -Vector2.UnitY,
                2 => new Vector2(float.Epsilon, 1f),
                3 => new Vector2(1f, 0.00000001f),
                _ => new Vector2(MathF.Cos(angle), MathF.Sin(angle)),
            };
            var origin = i % 4 == 0 ? new Vector2(MathF.Round(pos.Position.X), MathF.Round(pos.Position.Y)) : pos.Position;
            var ray = new CollisionRay(origin, dir, -1);
            RayCastResults[] Compare(float length, bool first)
            {
                RayCastResults[] Cast(int mode, List<EntityUid> visited)
                {
                    DynamicTreeBroadPhase.BenchMode = mode;
                    visited.Clear();
                    return physics.IntersectRayWithPredicate(pos.MapId, ray, length, uid =>
                    {
                        visited.Add(uid);
                        return visited.Count % 3 == 0;
                    }, first).ToArray();
                }
                var a = Cast(0, expectedPredicates);
                var b = Cast(1, actualPredicates);
                if (a.Length != b.Length || !expectedPredicates.SequenceEqual(actualPredicates))
                    throw new InvalidOperationException($"Ray count/order mismatch {i} {length} {first}");
                for (var j = 0; j < a.Length; j++)
                {
                    if (a[j].HitEntity != b[j].HitEntity || Bits(a[j].Distance) != Bits(b[j].Distance) ||
                        Bits(a[j].HitPos.X) != Bits(b[j].HitPos.X) || Bits(a[j].HitPos.Y) != Bits(b[j].HitPos.Y))
                        throw new InvalidOperationException($"Ray result mismatch {i} {length} {first} {j}");
                }
                cases++;
                allHits += a.Length;
                calls += expectedPredicates.Count;
                return a;
            }

            var length = lengths[i % lengths.Length];
            var results = Compare(length, false);
            Compare(length, true);
            foreach (var hit in results)
            {
                if (!float.IsFinite(hit.Distance) || hit.Distance <= 0f)
                    continue;
                Compare(hit.Distance, false);
                Compare(MathF.BitDecrement(hit.Distance), false);
                endpoint++;
                break;
            }
        }

        if (allHits == 0 || endpoint == 0)
            throw new InvalidOperationException("Insufficient parity coverage");
        Console.WriteLine($"UI_RAY_PARITY map={map} cases={cases} predicateCalls={calls} hits={allHits} endpoints={endpoint}");
        DynamicTreeBroadPhase.BenchMode = 0;
    }
}
