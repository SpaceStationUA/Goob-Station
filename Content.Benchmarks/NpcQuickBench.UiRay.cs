// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Content.Shared.Physics;
using Content.Shared.Holopad;
using Content.Shared.Interaction;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Dynamics;
using Robust.Shared.Maths;
using System.Reflection;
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
        var mode = Environment.GetEnvironmentVariable("UI_RAY_VARIANT") switch
        {
            "baseline" => 0,
            "candidate" => 1,
            _ => throw new InvalidOperationException("Unknown variant")
        };
        Console.WriteLine($"UI_VARIANT map={map} mode={mode} module={typeof(SharedPhysicsSystem).Module.ModuleVersionId}");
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
        CompareRayResults(map, anchors, transform, physics, entities.System<SharedBroadphaseSystem>());
        foreach (var item in opened)
            ui.CloseUi(item.Ui, key, item.User);

        var anchor = anchors.Coords[0];
        var far = entities.SpawnAttachedTo(null, new EntityCoordinates(anchor.EntityId, anchor.Position + new Vector2(8, 5)));
        ui.SetUi(far, key, new InterfaceData("HolopadBoundUserInterface", 2f, false));
        blocked.Add((far, opened[0].User));
        var candidates = opened.Concat(blocked).ToArray();
        bool[] CheckUi()
        {
            foreach (var pair in candidates)
                if (!ui.TryOpenUi(pair.Ui, key, pair.User))
                    throw new InvalidOperationException("Unable to open a UI during parity check");
            ui.Update(dt);
            return candidates.Select(p => ui.IsUiOpen(p.Ui, key, p.User)).ToArray();
        }

        var orig = CheckUi();
        var candidate = CheckUi();
        if (!orig.SequenceEqual(candidate) || orig.Take(24).Any(v => !v) || orig.Skip(24).Any(v => v))
            throw new InvalidOperationException("UI range or closure parity failed");
        Console.WriteLine($"UI_PARITY map={map} kept={opened.Count} bodies={fixtures} closed={blocked.Count}");
        // Warm the unmodified engine DLL and parallel dispatch before measuring it.
        var warmStart = Stopwatch.GetTimestamp();
        for (var i = 0; i < 30000; i++)
        {
            timing.CurTick = new GameTick(timing.CurTick.Value + 1);
            ui.Update(dt);
        }
        Console.WriteLine($"UI_WARM map={map} updates=30000 ms={TicksToUs(Stopwatch.GetTimestamp()-warmStart)/1000:F1}");
        foreach (var item in opened)
            ui.CloseUi(item.Ui, key, item.User);

        var previous = 0;
        foreach (var count in new[] {1, 4, 12, 24})
        {
            for (var i = previous; i < count; i++)
            {
                var item = opened[i];
                if (!ui.TryOpenUi(item.Ui, key, item.User))
                    throw new InvalidOperationException("Failed to reopen a valid UI");
            }
            previous = count;

            ui.Update(dt);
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
            var wall = new List<double>();
            var wallBlocks = new double[blocks];
            var cpuBlocks = new double[blocks];
            var mainBlocks = new double[blocks];

            for (var i = 0; i < 3000; i++)
            {
                timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                ui.Update(dt);
            }
            CheckStillOpen();
            for (var block = 0; block < blocks; block++)
            {
                for (var slot = 0; slot < 2; slot++)
                {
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
                    wall.AddRange(samples);
                    wallBlocks[block] += samples.Sum()/(2 * size);
                    cpuBlocks[block] += processNs/(2_000.0 * size);
                    mainBlocks[block] += mainNs/(2_000.0 * size);
                    CheckStillOpen();
                }
            }

            {
                var sorted = wall.Order().ToArray();
                string Print(double[] data) => string.Join(',', Enumerable.Range(0,blocks).Select(i => data[i].ToString("F5",CultureInfo.InvariantCulture)));
                Console.WriteLine($"UI_WALL map={map} users={count} mode={mode} n={sorted.Length} mean={sorted.Average():F3} p50={Percentile(sorted,.5):F3} p95={Percentile(sorted,.95):F3} p99={Percentile(sorted,.99):F3}");
                Console.WriteLine($"UI_BLOCK map={map} users={count} mode={mode} metric=wall us={Print(wallBlocks)}");
                Console.WriteLine($"UI_BLOCK map={map} users={count} mode={mode} metric=cpu us={Print(cpuBlocks)}");
                Console.WriteLine($"UI_BLOCK map={map} users={count} mode={mode} metric=main us={Print(mainBlocks)}");
            }
        }
        foreach (var item in opened)
            ui.CloseUi(item.Ui, key, item.User);
        entities.DeleteEntity(far);
        foreach (var target in targets)
            entities.DeleteEntity(target);
        RunRayScenarios(map, anchors, transform, physics, mode);
    }

    private static void RunRayScenarios(string map, AnchorSet anchors, SharedTransformSystem transform, SharedPhysicsSystem physics, int mode)
    {
        const int size = 192;
        const int blocks = 32;
        const int opaque = (int)CollisionGroup.Opaque;
        var scenarios = new (string Name, float Length, int Mask)[] {
            ("opaque2", 2f, opaque), ("opaque8", 8f, opaque), ("opaque20", 20f, opaque),
            ("all8", 8f, -1), ("miss8", 8f, 0), ("interaction2", 2f, (int)CollisionGroup.InteractImpassable)
        };
        var rays = new (MapId Map, CollisionRay Ray)[size];
        Func<EntityUid, bool> ignored = static _ => false;
        int Run(bool first, float length)
        {
            var hits = 0;
            for (var i = 0; i < size; i++)
            {
                var pair = rays[i];
                var results = physics.IntersectRayWithPredicate(pair.Map, pair.Ray, length, ignored, first);
                hits += ((List<RayCastResults>) results).Count;
            }
            return hits;
        }

        // Warm both query modes and JIT tiers in each uninstrumented engine process.
        for (var i = 0; i < size; i++)
        {
            var pos = transform.ToMapCoordinates(anchors.Coords[(i*19)%anchors.Coords.Count]);
            var dir = new Vector2(MathF.Cos(.432f*i), MathF.Sin(.432f*i));
            rays[i] = (pos.MapId, new CollisionRay(pos.Position, dir, i%2 == 0 ? opaque : -1));
        }
        for (var i = 0; i < 3200; i++)
            Run(i%8 < 4, i%16 < 8 ? 2f : 20f);

        Console.WriteLine($"FINAL_WARM map={map} mode={mode} rays={3200*size}");
        foreach (var scenario in scenarios)
        {
            for (var i = 0; i < size; i++)
            {
                var pos = transform.ToMapCoordinates(anchors.Coords[(i*19)%anchors.Coords.Count]);
                var dir = i%16 == 0 ? Vector2.UnitX : new Vector2(MathF.Cos(.432f*i), MathF.Sin(.432f*i));
                rays[i] = (pos.MapId, new CollisionRay(pos.Position, dir, scenario.Mask));
            }
            foreach (var first in new[] {true, false})
            {
                var length = scenario.Length;
                var expected = Run(first, length);
                for (var i = 0; i < 32; i++)
                    if (Run(first, length) != expected)
                        throw new InvalidOperationException("Unexpected hit count");
                var wall = new double[blocks];
                var cpu = new double[blocks];
                var alloc = new double[blocks];
                for (var block = 0; block < blocks; block++)
                {
                    for (var slot = 0; slot < 2; slot++)
                    {
                        var before = GC.GetAllocatedBytesForCurrentThread();
                        var cpuStart = CpuNs(3);
                        var start = Stopwatch.GetTimestamp();
                        var hits = Run(first, length);
                        var elapsed = Stopwatch.GetTimestamp()-start;
                        var cpuElapsed = CpuNs(3)-cpuStart;
                        var bytes = GC.GetAllocatedBytesForCurrentThread()-before;
                        if (hits != expected)
                            throw new InvalidOperationException("Hit count changed during benchmark");
                        wall[block] += TicksToUs(elapsed)/(2d*size);
                        cpu[block] += cpuElapsed/(2000d*size);
                        alloc[block] += bytes/(2d*size);
                    }
                }
                {
                    string Print(double[] data) => string.Join(',', Enumerable.Range(0,blocks).Select(i => data[i].ToString("F5",CultureInfo.InvariantCulture)));
                    var label = $"map={map} scenario={scenario.Name} first={(first ? 1 : 0)} mode={mode} rays={size} hits={expected}";
                    Console.WriteLine($"FINAL_BLOCK {label} metric=cpu data={Print(cpu)}");
                    Console.WriteLine($"FINAL_BLOCK {label} metric=wall data={Print(wall)}");
                    Console.WriteLine($"FINAL_BLOCK {label} metric=alloc data={Print(alloc)}");
                }
            }
        }
    }

    private static void CompareRayResults(string map, AnchorSet anchors, SharedTransformSystem transform, SharedPhysicsSystem physics, SharedBroadphaseSystem broadphase)
    {
        // Outside the measured region. Use the real grid enumerator and the public, unbounded
        // API to reproduce the old traversal independently for each process and its actual map.
        var getBroadphases = typeof(SharedBroadphaseSystem)
            .GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single(m => m.Name == "GetBroadphases" && !m.IsGenericMethod && m.GetParameters().Length == 3);
        var callbackType = getBroadphases.GetParameters()[2].ParameterType;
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
                expectedPredicates.Clear();
                actualPredicates.Clear();
                var expected = new List<RayCastResults>();
                var end = ray.Position + ray.Direction.Normalized() * length;
                var rayBox = new Box2(Vector2.Min(ray.Position, end), Vector2.Max(ray.Position, end));
                void Visit(Entity<BroadphaseComponent> component)
                {
                    var (_, rot, matrix, invMatrix) = transform.GetWorldPositionRotationMatrixWithInv(component.Owner);
                    var gridRay = new CollisionRay(Vector2.Transform(ray.Position, invMatrix),
                        new Angle(-rot.Theta).RotateVec(ray.Direction), ray.CollisionMask);
                    bool Check(in FixtureProxy proxy, in Vector2 point, float distance)
                    {
                        if ((first && expected.Count > 0) || distance > length ||
                            (proxy.Fixture.CollisionLayer & ray.CollisionMask) == 0 || !proxy.Fixture.Hard)
                            return true;
                        expectedPredicates.Add(proxy.Entity);
                        if (expectedPredicates.Count % 3 != 0)
                            expected.Add(new RayCastResults(distance, Vector2.Transform(point, matrix), proxy.Entity));
                        return true;
                    }
                    component.Comp.StaticTree.QueryRay(Check, gridRay);
                    component.Comp.DynamicTree.QueryRay(Check, gridRay);
                }

                Action<Entity<BroadphaseComponent>> visitor = Visit;
                var callback = visitor.Method.CreateDelegate(callbackType, visitor.Target);
                getBroadphases.Invoke(broadphase, new object[] { pos.MapId, rayBox, callback });
                expected.Sort((a, b) => a.Distance.CompareTo(b.Distance));
                var a = expected.ToArray();
                var b = physics.IntersectRayWithPredicate(pos.MapId, ray, length, uid =>
                {
                    actualPredicates.Add(uid);
                    return actualPredicates.Count % 3 == 0;
                }, first).ToArray();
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
    }
}
