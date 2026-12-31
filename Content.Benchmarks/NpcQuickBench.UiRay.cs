// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Content.Shared.Physics;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics;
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
        var transform = entities.System<SharedTransformSystem>();
        var physics = entities.System<SharedPhysicsSystem>();
        var maps = entities.System<SharedMapSystem>();
        var extra = new List<EntityUid>();
        // Exercise a map hit before the grid's trees, plus static and dynamic fixture combinations.
        foreach (var coord in anchors.Coords.Take(16))
        {
            var pos = transform.ToMapCoordinates(coord);
            extra.Add(entities.SpawnAttachedTo("MobHuman", new EntityCoordinates(maps.GetMap(pos.MapId), pos.Position)));
            extra.Add(entities.SpawnAttachedTo("CrateGeneric", coord));
        }
        CompareRayResults(map, anchors, transform, physics);
        foreach (var entity in extra)
            entities.DeleteEntity(entity);
        const int size = 192;
        const int blocks = 32;
        const int opaque = (int)CollisionGroup.Opaque;
        var scenarios = new (string Name, float Length, int Mask)[] {
            ("opaque2", 2f, opaque), ("opaque8", 8f, opaque), ("opaque20", 20f, opaque),
            ("all8", 8f, -1), ("miss8", 8f, 0), ("interaction2", 2f, (int)CollisionGroup.InteractImpassable)
        };
        var rays = new (MapId Map, CollisionRay Ray)[size];
        // Mirror the reference-state overload used by SharedInteractionSystem.
        Func<EntityUid, bool> ignored = static _ => false;
        Func<EntityUid, Func<EntityUid, bool>, bool> predicate = static (uid, check) => check(uid);
        var orientation = Enumerable.Range(0, blocks).Select(i => i % 4).ToArray();
        new System.Random(DefaultSeed).Shuffle<int>(orientation.AsSpan());
        int Run(int mode, bool first, float length)
        {
            var hits = 0;
            for (var i = 0; i < size; i++)
            {
                var pair = rays[i];
                var results = mode switch
                {
                    0 => physics.IntersectRayWithPredicateBaseline(pair.Map, pair.Ray, ignored, predicate, length, first),
                    1 => physics.IntersectRayWithPredicateShared(pair.Map, pair.Ray, ignored, predicate, length, first),
                    2 => physics.IntersectRayWithPredicateEarly(pair.Map, pair.Ray, ignored, predicate, length, first),
                    _ => physics.IntersectRayWithPredicate(pair.Map, pair.Ray, ignored, predicate, length, first)
                };
                hits += ((List<RayCastResults>) results).Count;
            }
            return hits;
        }

        // Warm both code paths before sampling short and long casts.
        for (var i = 0; i < size; i++)
        {
            var pos = transform.ToMapCoordinates(anchors.Coords[(i*19)%anchors.Coords.Count]);
            var dir = new Vector2(MathF.Cos(.432f*i), MathF.Sin(.432f*i));
            rays[i] = (pos.MapId, new CollisionRay(pos.Position, dir, i%2 == 0 ? opaque : -1));
        }
        for (var i = 0; i < 800; i++)
            Run(i % 4, i%8 < 4, i%16 < 8 ? 2f : 20f);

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
                var expected = Run(0, first, length);
                for (var i = 0; i < 32; i++)
                    if (Run(i % 4, first, length) != expected)
                        throw new InvalidOperationException("Unexpected hit count");
                var wall = new double[4,blocks];
                var cpu = new double[4,blocks];
                var alloc = new double[4,blocks];
                for (var block = 0; block < blocks; block++)
                {
                    for (var slot = 0; slot < 8; slot++)
                    {
                        var mode = (orientation[block] + (slot < 4 ? slot : 7 - slot)) % 4;
                        var before = GC.GetAllocatedBytesForCurrentThread();
                        var cpuStart = CpuNs(3);
                        var start = Stopwatch.GetTimestamp();
                        var hits = Run(mode, first, length);
                        var elapsed = Stopwatch.GetTimestamp()-start;
                        var cpuElapsed = CpuNs(3)-cpuStart;
                        var bytes = GC.GetAllocatedBytesForCurrentThread()-before;
                        if (hits != expected)
                            throw new InvalidOperationException("Hit count changed during benchmark");
                        wall[mode,block] += TicksToUs(elapsed)/(2d*size);
                        cpu[mode,block] += cpuElapsed/(2000d*size);
                        alloc[mode,block] += bytes/(2d*size);
                    }
                }
                for (var mode = 0; mode < 4; mode++)
                {
                    string Print(double[,] data) => string.Join(',', Enumerable.Range(0,blocks).Select(i => data[mode,i].ToString("F5",CultureInfo.InvariantCulture)));
                    var label = $"map={map} scenario={scenario.Name} first={(first ? 1 : 0)} mode={mode} rays={size} hits={expected}";
                    Console.WriteLine($"FIRST_BLOCK {label} metric=cpu data={Print(cpu)}");
                    Console.WriteLine($"FIRST_BLOCK {label} metric=wall data={Print(wall)}");
                    Console.WriteLine($"FIRST_BLOCK {label} metric=alloc data={Print(alloc)}");
                }
            }
        }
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
                expectedPredicates.Clear();
                actualPredicates.Clear();
                bool Ignore(EntityUid uid, List<EntityUid> visited)
                {
                    visited.Add(uid);
                    return (i % 5) switch
                    {
                        0 => false,
                        1 => true,
                        2 => visited.Count == 1,
                        3 => visited.Count % 3 == 0,
                        _ => visited.Count < 3
                    };
                }
                var a = physics.IntersectRayWithPredicateBaseline(pos.MapId, ray, expectedPredicates, Ignore, length, first).ToArray();
                for (var mode = 1; mode <= 3; mode++)
                {
                    actualPredicates.Clear();
                    var b = (mode switch
                    {
                        1 => physics.IntersectRayWithPredicateShared(pos.MapId, ray, actualPredicates, Ignore, length, first),
                        2 => physics.IntersectRayWithPredicateEarly(pos.MapId, ray, actualPredicates, Ignore, length, first),
                        _ => physics.IntersectRayWithPredicate(pos.MapId, ray, actualPredicates, Ignore, length, first)
                    }).ToArray();
                    if (a.Length != b.Length || !expectedPredicates.SequenceEqual(actualPredicates))
                        throw new InvalidOperationException($"Ray count/order mismatch {mode} {i} {length} {first}");
                    for (var j = 0; j < a.Length; j++)
                    {
                        if (a[j].HitEntity != b[j].HitEntity || Bits(a[j].Distance) != Bits(b[j].Distance) ||
                            Bits(a[j].HitPos.X) != Bits(b[j].HitPos.X) || Bits(a[j].HitPos.Y) != Bits(b[j].HitPos.Y))
                            throw new InvalidOperationException($"Ray result mismatch {mode} {i} {length} {first} {j}");
                    }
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
                Compare(hit.Distance, true);
                Compare(MathF.BitDecrement(hit.Distance), true);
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
