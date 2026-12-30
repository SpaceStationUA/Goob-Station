// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Content.IntegrationTests.Pair;
using Content.Shared.Follower;
using Content.Shared.Shuttles.Components;
using NUnit.Framework;
using Robust.Server.Physics;
using Robust.Shared;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Dynamics.Contacts;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Threading;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class PhysicsNativeParityTest
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint AbiVersionDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int LastTrapCodeDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint LayoutProbeDelegate(nint node, nint scratch);

    private static string RequirePhysicsCoreLib()
    {
        var env = Environment.GetEnvironmentVariable("PHYSICS_CORE_LIB");
        if (!string.IsNullOrWhiteSpace(env))
        {
            Assert.That(File.Exists(env), Is.True, $"PHYSICS_CORE_LIB does not exist: {env}");
            return env;
        }

        var fileName = OperatingSystem.IsWindows() ? "physics_core.dll" :
            OperatingSystem.IsMacOS() ? "libphysics_core.dylib" : "libphysics_core.so";
        var packaged = Path.Combine(AppContext.BaseDirectory, "native", fileName);
        if (File.Exists(packaged))
            return packaged;
        var besideAssembly = Path.Combine(AppContext.BaseDirectory, fileName);
        if (File.Exists(besideAssembly))
            return besideAssembly;

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir != null; i++)
        {
            var candidate = Path.Combine(dir.FullName, "Tools", "native", "physics-core", fileName);
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        var message = $"Could not locate {fileName}. Build the physics core or set PHYSICS_CORE_LIB.";
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CI")))
            Assert.Ignore(message);
        Assert.Fail(message);
        return string.Empty;
    }

    private static object RequireNativeBroadphase(TestPair pair)
    {
        var broadphase = pair.Server.System<SharedBroadphaseSystem>();
        var field = typeof(SharedBroadphaseSystem).GetField(
            "NativeBroadphase", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.That(field, Is.Not.Null, "SharedBroadphaseSystem.NativeBroadphase field not found");
        var value = field!.GetValue(broadphase);
        Assert.That(value, Is.Not.Null, "NativeBroadphase hook was not initialized");
        return value!;
    }

    private static object RequireServerPhysicsSystem(TestPair pair)
    {
        return pair.Server.System<SharedPhysicsSystem>();
    }

    private static T GetInternalProperty<T>(object obj, string name)
    {
        var prop = obj.GetType().GetProperty(
            name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.That(prop, Is.Not.Null, $"{obj.GetType().FullName}.{name} property not found");
        return (T) prop!.GetValue(obj)!;
    }

    private static void InvokeInternalMethod(object obj, string name)
    {
        var method = obj.GetType().GetMethod(
            name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
        Assert.That(method, Is.Not.Null, $"{obj.GetType().FullName}.{name} method not found");
        method!.Invoke(obj, null);
    }

    private static void ResetBroadphaseCounters(TestPair pair)
    {
        InvokeInternalMethod(RequireNativeBroadphase(pair), "ResetCounters");
    }

    private static void ResetSolverCounters(TestPair pair)
    {
        InvokeInternalMethod(RequireServerPhysicsSystem(pair), "ResetNativeCounters");
    }

    private static void ResetNativeCounters(TestPair pair)
    {
        ResetBroadphaseCounters(pair);
        ResetSolverCounters(pair);
    }

    private static long GetBroadphaseCounter(TestPair pair, string name)
    {
        return GetInternalProperty<long>(RequireNativeBroadphase(pair), name);
    }

    private static long GetSolverCounter(TestPair pair, string name)
    {
        return GetInternalProperty<long>(RequireServerPhysicsSystem(pair), name);
    }

    private static float GetSolverFloatCounter(TestPair pair, string name)
    {
        return GetInternalProperty<float>(RequireServerPhysicsSystem(pair), name);
    }

    private static async Task ConfigureLibraryAndMode(
        TestPair pair,
        string? libPath,
        int broadphaseMode,
        int solverMode)
    {
        await pair.Server.WaitAssertion(() =>
        {
            pair.Server.CfgMan.SetCVar(PhysicsNativeCVars.NativeLib, libPath ?? string.Empty);
            pair.Server.CfgMan.SetCVar(PhysicsNativeCVars.BroadphaseNative, broadphaseMode);
            pair.Server.CfgMan.SetCVar(PhysicsNativeCVars.SolverNative, solverMode);
        });
    }

    private sealed class PhysicsScene
    {
        public EntityUid MapUid;
        public MapId MapId;
        public EntityUid GridUid;
        public MapGridComponent Grid = default!;
        public readonly List<EntityUid> Dynamics = new();
        public readonly List<EntityUid> Statics = new();
        public readonly List<EntityUid> Sundries = new();
    }

    private static async Task<PhysicsScene> CreatePhysicsScene(
        TestPair pair,
        int width = 12,
        int height = 8)
    {
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapSys = server.System<SharedMapSystem>();
        var xformSys = server.System<SharedTransformSystem>();
        var physicsSys = server.System<SharedPhysicsSystem>();
        var scene = new PhysicsScene();

        await server.WaitAssertion(() =>
        {
            scene.MapUid = mapSys.CreateMap(out var mapId);
            scene.MapId = mapId;
            var grid = mapSys.CreateGridEntity(mapId);
            scene.GridUid = grid.Owner;
            scene.Grid = grid.Comp;

            // A single floor row keeps dynamic bodies resting in persistent contact with static fixtures.
            for (var x = 0; x < width; x++)
                mapSys.SetTile(scene.GridUid, scene.Grid, new Vector2i(x, 0), new Tile(1));

            // Static fixtures populate StaticTree.
            for (var x = 1; x < width - 1; x++)
            {
                if (x == 6)
                    continue;
                var coord = mapSys.GridTileToLocal(scene.GridUid, scene.Grid, new Vector2i(x, 0));
                scene.Statics.Add(entMan.SpawnAtPosition("WallSolid", coord));
            }

            // A disabled static body populates StaticSundriesTree.
            var sundryCoord = mapSys.GridTileToLocal(scene.GridUid, scene.Grid, new Vector2i(width - 2, 0));
            var sundry = entMan.SpawnAtPosition("WallSolid", sundryCoord);
            scene.Sundries.Add(sundry);
            physicsSys.SetCanCollide(sundry, false);

            // Deterministic colliding dynamic cluster above the floor.
            var basePos = new Vector2(width * 0.5f, 1.55f);
            var protos = new[]
            {
                "FoodApple", "FoodApple", "CrateGeneric", "FoodApple", "AirCanister",
                "FoodApple", "CrateGeneric", "FoodApple", "AirCanister", "FoodApple",
            };
            for (var i = 0; i < protos.Length; i++)
            {
                var angle = MathF.Tau * i / protos.Length;
                var offset = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * (0.18f + (i % 3) * 0.07f);
                offset.Y += (i % 2) * 0.12f;
                var uid = entMan.SpawnAtPosition(protos[i],
                    new EntityCoordinates(scene.GridUid, basePos + offset));
                entMan.RemoveComponent<SpaceGarbageComponent>(uid);
                scene.Dynamics.Add(uid);
            }
        });

        await server.WaitAssertion(() =>
        {
            for (var i = 0; i < scene.Dynamics.Count; i++)
            {
                var uid = scene.Dynamics[i];
                var angle = MathF.Tau * i / scene.Dynamics.Count;
                var velocity = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * 0.35f;
                var body = entMan.GetComponent<PhysicsComponent>(uid);
                physicsSys.SetSleepingAllowed(uid, body, false);
                physicsSys.SetLinearVelocity(uid, velocity, dirty: false, wakeBody: true);
                physicsSys.SetAwake(new Entity<PhysicsComponent>(uid, body), true);
            }
        });

        return scene;
    }

    private static async Task NudgeDynamics(TestPair pair, PhysicsScene scene, float speed = 0.25f)
    {
        await pair.Server.WaitAssertion(() =>
        {
            var entMan = pair.Server.ResolveDependency<IEntityManager>();
            var physicsSys = pair.Server.System<SharedPhysicsSystem>();
            for (var i = 0; i < scene.Dynamics.Count; i++)
            {
                var uid = scene.Dynamics[i];
                var body = entMan.GetComponent<PhysicsComponent>(uid);
                var angle = MathF.Tau * i / Math.Max(1, scene.Dynamics.Count);
                physicsSys.SetLinearVelocity(uid, new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * speed,
                    dirty: false, wakeBody: true);
                physicsSys.SetAwake(new Entity<PhysicsComponent>(uid, body), true);
            }
        });
    }

    private sealed class BodyMotionState
    {
        public UidIndex Uid;
        public Vector2 Position;
        public float Rotation;
        public Vector2 LinearVelocity;
        public float AngularVelocity;
        public bool Awake;
        public float SleepTime;
        public int ContactCount;
    }

    private readonly record struct UidIndex(int Id);

    private static async Task<List<BodyMotionState>> CaptureMotionStates(
        TestPair pair,
        IReadOnlyList<EntityUid> entities)
    {
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var xformSys = server.System<SharedTransformSystem>();
        var result = new List<BodyMotionState>(entities.Count);

        await server.WaitAssertion(() =>
        {
            foreach (var uid in entities)
            {
                var body = entMan.GetComponent<PhysicsComponent>(uid);
                var xform = entMan.GetComponent<TransformComponent>(uid);
                var (pos, rot) = xformSys.GetWorldPositionRotation(xform);
                result.Add(new BodyMotionState
                {
                    Uid = new UidIndex(uid.Id),
                    Position = pos,
                    Rotation = (float) rot,
                    LinearVelocity = body.LinearVelocity,
                    AngularVelocity = body.AngularVelocity,
                    Awake = body.Awake,
                    SleepTime = body.SleepTime,
                    ContactCount = body.ContactCount,
                });
            }
        });

        return result;
    }

    private static void AssertMotionParity(
        IReadOnlyList<BodyMotionState> baseline,
        IReadOnlyList<BodyMotionState> current,
        float tolerance,
        string label)
    {
        Assert.That(current.Count, Is.EqualTo(baseline.Count), $"{label}: body count mismatch");
        for (var i = 0; i < baseline.Count; i++)
        {
            var a = baseline[i];
            var b = current[i];
            var pos = Vector2.Distance(a.Position, b.Position);
            var rot = MathF.Abs(MathF.IEEERemainder(a.Rotation - b.Rotation, MathF.Tau));
            var lin = Vector2.Distance(a.LinearVelocity, b.LinearVelocity);
            var ang = MathF.Abs(a.AngularVelocity - b.AngularVelocity);
            var sleep = MathF.Abs(a.SleepTime - b.SleepTime);
            Assert.That(float.IsFinite(pos) && float.IsFinite(rot) && float.IsFinite(lin) &&
                        float.IsFinite(ang) && float.IsFinite(sleep), Is.True,
                $"{label}: body {i} has a non-finite motion delta");
            Assert.That(pos, Is.LessThanOrEqualTo(tolerance),
                $"{label}: body {i} position diff {pos:E3} (baseline={a.Position}, current={b.Position})");
            Assert.That(rot, Is.LessThanOrEqualTo(tolerance),
                $"{label}: body {i} rotation diff {rot:E3}");
            Assert.That(lin, Is.LessThanOrEqualTo(tolerance),
                $"{label}: body {i} linear velocity diff {lin:E3}");
            Assert.That(ang, Is.LessThanOrEqualTo(tolerance),
                $"{label}: body {i} angular velocity diff {ang:E3}");
            Assert.That(sleep, Is.LessThanOrEqualTo(tolerance),
                $"{label}: body {i} sleep time diff {sleep:E3}");
            Assert.That(b.Awake, Is.EqualTo(a.Awake), $"{label}: body {i} awake mismatch");
            Assert.That(b.ContactCount, Is.EqualTo(a.ContactCount), $"{label}: body {i} contact count mismatch");
        }
    }

    private static async Task<Dictionary<string, List<EntityUid>>> RunQuerySuite(
        TestPair pair,
        PhysicsScene scene)
    {
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapSys = server.System<SharedMapSystem>();
        var xformSys = server.System<SharedTransformSystem>();
        var lookup = entMan.System<EntityLookupSystem>();
        var results = new Dictionary<string, List<EntityUid>>();

        await server.WaitAssertion(() =>
        {
            var points = new[]
            {
                new EntityCoordinates(scene.GridUid, new Vector2(3.0f, 1.0f)),
                new EntityCoordinates(scene.GridUid, new Vector2(6.5f, 1.5f)),
                new EntityCoordinates(scene.GridUid, new Vector2(10.5f, 0.5f)),
            };
            var flagSets = new[]
            {
                LookupFlags.Static,
                LookupFlags.Static | LookupFlags.StaticSundries,
                LookupFlags.Static | LookupFlags.Dynamic | LookupFlags.StaticSundries | LookupFlags.Approximate,
            };
            var set = new HashSet<EntityUid>();
            for (var p = 0; p < points.Length; p++)
            {
                var world = xformSys.ToMapCoordinates(points[p]);
                for (var f = 0; f < flagSets.Length; f++)
                {
                    set.Clear();
                    lookup.GetEntitiesInRange(world.MapId, world.Position, 2.5f, set, flagSets[f]);
                    results[$"untyped:{p}:{f}"] = set.OrderBy(e => e.Id).ToList();
                }
            }

            var typed = new HashSet<Entity<PhysicsComponent>>();
            lookup.GetEntitiesInRange<PhysicsComponent>(
                xformSys.ToMapCoordinates(points[1]),
                3.0f,
                typed,
                LookupFlags.Static | LookupFlags.Dynamic | LookupFlags.Approximate);
            results["typed:physics"] = typed.Select(e => e.Owner).OrderBy(e => e.Id).ToList();
        });

        return results;
    }

    private static void AssertQueryResultsEqual(
        Dictionary<string, List<EntityUid>> baseline,
        Dictionary<string, List<EntityUid>> current,
        string label)
    {
        Assert.That(current.Keys, Is.EquivalentTo(baseline.Keys), $"{label}: query key set mismatch");
        foreach (var key in baseline.Keys)
        {
            Assert.That(current[key], Is.EqualTo(baseline[key]),
                $"{label}: query '{key}' result mismatch");
        }
    }

    [Test]
    public void TestAbiLayoutAndVersion()
    {
        var libPath = RequirePhysicsCoreLib();
        var serverAssembly = typeof(PhysicsNativeCVars).Assembly;
        void AssertStructSize(string typeName, int expectedSize)
        {
            var type = serverAssembly.GetType(typeName, throwOnError: false);
            Assert.That(type, Is.Not.Null, $"Type {typeName} not found in Robust.Server");
            Assert.That(Marshal.SizeOf(type!), Is.EqualTo(expectedSize), $"{typeName} size mismatch");
        }

        AssertStructSize("Robust.Server.Physics.BvhNode", 32);
        AssertStructSize("Robust.Server.Physics.RawContactScratch", 152);
        AssertStructSize("Robust.Server.Physics.RawBvhBuildArgs", 112);
        AssertStructSize("Robust.Server.Physics.RawBvhQueryArgs", 72);
        AssertStructSize("Robust.Server.Physics.RawBvhBatchQueryArgs", 120);
        AssertStructSize("Robust.Server.Physics.RawIslandSolveArgs", 632);

        var abiType = serverAssembly.GetType("Robust.Server.Physics.PhysicsCoreAbi", throwOnError: false);
        Assert.That(abiType, Is.Not.Null, "PhysicsCoreAbi type not found");
        object? Constant(string name)
        {
            var field = abiType!.GetField(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, $"PhysicsCoreAbi.{name} not found");
            return field!.GetRawConstantValue();
        }

        Assert.That(Convert.ToUInt32(Constant("AbiVersion")), Is.EqualTo(1u));
        Assert.That(Convert.ToInt32(Constant("StatusOk")), Is.EqualTo(0));
        Assert.That(Convert.ToInt32(Constant("StatusOverflow")), Is.EqualTo(1));
        Assert.That(Convert.ToInt32(Constant("StatusFallback")), Is.EqualTo(2));
        Assert.That(Convert.ToInt32(Constant("StatusInvalidArgs")), Is.EqualTo(-1));
        Assert.That(Convert.ToByte(Constant("BodyTypeKinematic")), Is.EqualTo(0));
        Assert.That(Convert.ToByte(Constant("BodyTypeKinematicController")), Is.EqualTo(2));
        Assert.That(Convert.ToByte(Constant("BodyTypeStatic")), Is.EqualTo(4));
        Assert.That(Convert.ToByte(Constant("BodyTypeDynamic")), Is.EqualTo(8));
        Assert.That(Convert.ToByte(Constant("ManifoldTypeInvalid")), Is.EqualTo(0));
        Assert.That(Convert.ToByte(Constant("ManifoldTypeCircles")), Is.EqualTo(1));
        Assert.That(Convert.ToByte(Constant("ManifoldTypeFaceA")), Is.EqualTo(2));
        Assert.That(Convert.ToByte(Constant("ManifoldTypeFaceB")), Is.EqualTo(3));

        Assert.That(NativeLibrary.TryLoad(libPath, out var handle), Is.True, $"Failed to load {libPath}");
        try
        {
            var prefix = NativeLibrary.TryGetExport(handle, "physics_core_last_trap_code", out _) ? "physics_core" : "blood";
            Assert.That(NativeLibrary.TryGetExport(handle, $"{prefix}_last_trap_code", out var trapPtr), Is.True);
            var lastTrapCode = Marshal.GetDelegateForFunctionPointer<LastTrapCodeDelegate>(trapPtr);
            Assert.That(NativeLibrary.TryGetExport(handle, "physics_core_abi_version", out var versionPtr), Is.True);
            var version = Marshal.GetDelegateForFunctionPointer<AbiVersionDelegate>(versionPtr)();
            Assert.That(lastTrapCode(), Is.Zero);
            Assert.That(version, Is.EqualTo(1u));

            foreach (var export in new[]
                     {
                         "physics_core_bvh_build", "physics_core_bvh_query_aabb", "physics_core_bvh_query_batch",
                         "physics_core_solve_islands", "physics_core_abi_layout_probe",
                         $"{prefix}_thread_enter", $"{prefix}_thread_leave",
                     })
            {
                Assert.That(NativeLibrary.TryGetExport(handle, export, out _), Is.True,
                    $"Missing native export {export}");
            }

            Assert.That(NativeLibrary.TryGetExport(handle, "physics_core_abi_layout_probe", out var probePtr), Is.True);
            var probe = Marshal.GetDelegateForFunctionPointer<LayoutProbeDelegate>(probePtr);
            var result = probe(0, 0);
            Assert.That(lastTrapCode(), Is.Zero);
            Assert.That(result, Is.EqualTo(0u));
        }
        finally
        {
            NativeLibrary.Free(handle);
        }
    }

    [Test]
    public async Task TestBroadphaseShadowParityAndStaticMutation()
    {
        var libPath = RequirePhysicsCoreLib();
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapSys = server.System<SharedMapSystem>();
        var physicsSys = server.System<SharedPhysicsSystem>();

        await ConfigureLibraryAndMode(pair, libPath, 1, 0);
        await server.WaitAssertion(() => ResetBroadphaseCounters(pair));

        var scene = await CreatePhysicsScene(pair);
        await server.WaitRunTicks(8);

        await server.WaitAssertion(() =>
        {
            Assert.That(GetBroadphaseCounter(pair, "ShadowChecks"), Is.GreaterThan(0),
                "Mode 1 broadphase did not perform shadow checks during physics ticks");
            Assert.That(GetBroadphaseCounter(pair, "ShadowMismatches"), Is.EqualTo(0));
            Assert.That(GetBroadphaseCounter(pair, "Fallbacks"), Is.EqualTo(0));
            Assert.That(GetBroadphaseCounter(pair, "NativeContactQueries"), Is.GreaterThan(0));
        });

        var baselineQueries = await RunQuerySuite(pair, scene);
        await server.WaitAssertion(() =>
        {
            Assert.That(GetBroadphaseCounter(pair, "ShadowChecks"), Is.GreaterThan(0));
            Assert.That(GetBroadphaseCounter(pair, "ShadowMismatches"), Is.EqualTo(0));
            Assert.That(GetBroadphaseCounter(pair, "NativeSingleQueries"), Is.GreaterThan(0));
            Assert.That(baselineQueries.Values.Any(v => v.Count > 0), Is.True,
                "Expected non-empty static query results");
        });

        // Static tree mutation: move an existing wall, add a new one, and toggle fixture hardness.
        var rebuildsBefore = 0L;
        await server.WaitAssertion(() =>
        {
            rebuildsBefore = GetBroadphaseCounter(pair, "Rebuilds");
            var movedWall = scene.Statics[0];
            var newCoord = mapSys.GridTileToLocal(scene.GridUid, scene.Grid, new Vector2i(5, 0));
            server.System<SharedTransformSystem>().SetCoordinates(movedWall, newCoord);

            var added = entMan.SpawnAtPosition("WallSolid",
                mapSys.GridTileToLocal(scene.GridUid, scene.Grid, new Vector2i(8, 0)));
            scene.Statics.Add(added);

            var hardWall = scene.Statics[1];
            var fixtures = entMan.GetComponent<FixturesComponent>(hardWall);
            var fixture = fixtures.Fixtures.Values.First();
            physicsSys.SetHard(hardWall, fixture, false);
            physicsSys.SetHard(hardWall, fixture, true);
        });
        await server.WaitRunTicks(2);

        await server.WaitAssertion(() =>
        {
            Assert.That(GetBroadphaseCounter(pair, "Rebuilds"), Is.GreaterThan(rebuildsBefore),
                "Static tree mutation did not invalidate the flat BVH cache");
            Assert.That(GetBroadphaseCounter(pair, "ShadowMismatches"), Is.EqualTo(0));
        });

        var mutatedQueries = await RunQuerySuite(pair, scene);
        Assert.That(mutatedQueries.Values.Any(v => v.Count > 0), Is.True);

        await server.WaitRunTicks(4);
        await server.WaitAssertion(() =>
        {
            Assert.That(GetBroadphaseCounter(pair, "ShadowChecks"), Is.GreaterThan(0));
            Assert.That(GetBroadphaseCounter(pair, "ShadowMismatches"), Is.EqualTo(0));
            Assert.That(GetBroadphaseCounter(pair, "Fallbacks"), Is.EqualTo(0));
        });

        await ConfigureLibraryAndMode(pair, libPath, 0, 0);
        await pair.CleanReturnAsync();
    }

    [TestCase(0)]
    [TestCase(2)]
    public async Task SensorExitCanRemoveNextContactWithoutSkippingTheRest(int mode)
    {
        var libPath = RequirePhysicsCoreLib();
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        await ConfigureLibraryAndMode(pair, libPath, mode, mode);
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var physics = server.System<SharedPhysicsSystem>();
        var observers = new EntityUid[3];
        await server.WaitAssertion(() =>
        {
            // A second physics substep would conceal a skipped contact.
            server.CfgMan.SetCVar(CVars.TargetMinimumTickrate, server.CfgMan.GetCVar(CVars.NetTickrate));
            var maps = server.System<SharedMapSystem>();
            for (var x = 1; x <= 41; x++)
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);
        });

        // Insert the three sensor pairs in a known order, regardless of broadphase traversal order.
        for (var i = 0; i < observers.Length; i++)
        {
            await server.WaitAssertion(() =>
            {
                // A camera's light sensor has a five-tile radius. Keep the exit clear of its neighbour.
                var pos = new EntityCoordinates(map.Grid.Owner, new Vector2(1.5f + 16 * i, 0.5f));
                em.SpawnEntity("SurveillanceCameraGeneral", pos);
                observers[i] = em.SpawnEntity("MobObserver", pos);
            });
            await server.WaitRunTicks(1);
        }

        await server.WaitAssertion(() =>
        {
            Contact? previous = null;
            foreach (var uid in observers)
            {
                var contacts = physics.GetContacts(uid);
                Assert.That(contacts.MoveNext(out var contact), Is.True);
                Assert.That(contact!.IsTouching, Is.True);
                if (previous != null)
                    Assert.That(previous.MapNode.Next?.Value, Is.SameAs(contact));
                previous = contact;
            }

            em.AddComponent<TestDisableOnSensorExitComponent>(observers[0]).Target = observers[1];
            var transform = server.System<SharedTransformSystem>();
            foreach (var uid in new[] { observers[0], observers[2] })
            {
                var xform = em.GetComponent<TransformComponent>(uid);
                transform.SetLocalPosition(uid, xform.LocalPosition + 7 * Vector2.UnitX, xform);
                var body = em.GetComponent<PhysicsComponent>(uid);
                physics.SetAwake((uid, body), true);
                Assert.That(body.ContactCount, Is.EqualTo(1));
            }
        });

        await server.WaitRunTicks(1);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<PhysicsComponent>(observers[0]).ContactCount, Is.Zero);
            Assert.That(em.GetComponent<PhysicsComponent>(observers[1]).CanCollide, Is.False);
            Assert.That(em.GetComponent<PhysicsComponent>(observers[2]).ContactCount, Is.Zero,
                "The independent third contact was skipped after the second contact was removed.");
        });
        await pair.CleanReturnAsync();
    }

    private sealed class SensorExitSystem : EntitySystem
    {
        [Dependency] private readonly SharedPhysicsSystem _physics = default!;

        public override void Initialize()
        {
            base.Initialize();
            SubscribeLocalEvent<TestDisableOnSensorExitComponent, EndCollideEvent>(OnExit);
        }

        private void OnExit(Entity<TestDisableOnSensorExitComponent> ent, ref EndCollideEvent args)
        {
            _physics.SetCanCollide(ent.Comp.Target, false);
        }
    }

    [TestCase(0)]
    [TestCase(2)]
    public async Task ObserverDropsContactsWhenFollowingContainedTarget(int mode)
    {
        var libPath = RequirePhysicsCoreLib();
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        await ConfigureLibraryAndMode(pair, libPath, mode, mode);
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var follow = server.System<FollowerSystem>();
        EntityUid observer = default;
        EntityUid target = default;
        await server.WaitAssertion(() =>
        {
            var containers = server.System<SharedContainerSystem>();
            var box = em.SpawnEntity(null, map.GridCoords);
            var storage = containers.EnsureContainer<Container>(box, "follow-test");
            target = em.SpawnEntity("MobHuman", map.GridCoords);
            Assert.That(containers.Insert(target, storage), Is.True);

            // The camera light is a real GhostImpassable sensor.
            em.SpawnEntity("SurveillanceCameraGeneral", map.GridCoords);
            observer = em.SpawnEntity("MobObserver", map.GridCoords);
        });

        await server.WaitRunTicks(2);
        await server.WaitAssertion(() =>
        {
            var body = em.GetComponent<PhysicsComponent>(observer);
            Assert.That(body.ContactCount, Is.Positive, "The observer must start in contact with the sensor.");
            follow.StartFollowingEntity(observer, target);
            Assert.That(em.GetComponent<TransformComponent>(observer).ParentUid, Is.EqualTo(target));
            Assert.That(body.ContactCount, Is.Zero, "A contained observer must not retain contacts with removed proxies.");
        });

        await server.WaitRunTicks(1);
        await server.WaitAssertion(() => follow.StopFollowingEntity(observer, target));
        await server.WaitRunTicks(2);
        await server.WaitAssertion(() =>
            Assert.That(em.GetComponent<PhysicsComponent>(observer).ContactCount, Is.Positive,
                "Contacts must be rebuilt when the observer rejoins the grid."));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TestBroadphaseModesParity()
    {
        var libPath = RequirePhysicsCoreLib();
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;

        await ConfigureLibraryAndMode(pair, libPath, 0, 0);
        var scene = await CreatePhysicsScene(pair);
        await server.WaitRunTicks(3);

        Dictionary<string, List<EntityUid>>? baselineResults = null;
        foreach (var mode in new[] { 0, 3, 2, 1 })
        {
            await ConfigureLibraryAndMode(pair, libPath, mode, 0);
            await server.WaitAssertion(() => ResetNativeCounters(pair));

            var results = await RunQuerySuite(pair, scene);
            if (mode == 0)
            {
                baselineResults = results;
            }
            else
            {
                Assert.That(baselineResults, Is.Not.Null);
                AssertQueryResultsEqual(baselineResults!, results, $"broadphase mode {mode}");
            }

            await server.WaitAssertion(() =>
            {
                switch (mode)
                {
                    case 0:
                        Assert.That(GetBroadphaseCounter(pair, "SingleQueries"), Is.EqualTo(0));
                        Assert.That(GetBroadphaseCounter(pair, "ContactQueries"), Is.EqualTo(0));
                        Assert.That(GetBroadphaseCounter(pair, "NativeBuilds"), Is.EqualTo(0));
                        Assert.That(GetBroadphaseCounter(pair, "CSharpBuilds"), Is.EqualTo(0));
                        break;
                    case 3:
                        Assert.That(GetBroadphaseCounter(pair, "CSharpSingleQueries"), Is.GreaterThan(0));
                        Assert.That(GetBroadphaseCounter(pair, "CSharpBuilds"), Is.GreaterThan(0));
                        Assert.That(GetBroadphaseCounter(pair, "NativeSingleQueries"), Is.EqualTo(0));
                        Assert.That(GetBroadphaseCounter(pair, "Fallbacks"), Is.EqualTo(0));
                        break;
                    case 2:
                        Assert.That(GetBroadphaseCounter(pair, "NativeSingleQueries"), Is.GreaterThan(0));
                        Assert.That(GetBroadphaseCounter(pair, "NativeBuilds"), Is.GreaterThan(0));
                        Assert.That(GetBroadphaseCounter(pair, "CSharpSingleQueries"), Is.EqualTo(0));
                        Assert.That(GetBroadphaseCounter(pair, "Fallbacks"), Is.EqualTo(0));
                        break;
                    case 1:
                        Assert.That(GetBroadphaseCounter(pair, "ShadowChecks"), Is.GreaterThan(0));
                        Assert.That(GetBroadphaseCounter(pair, "ShadowMismatches"), Is.EqualTo(0));
                        Assert.That(GetBroadphaseCounter(pair, "Fallbacks"), Is.EqualTo(0));
                        break;
                }
            });
        }

        // Exercise per-contact static queries on physics ticks for each backend.
        foreach (var mode in new[] { 0, 3, 2, 1 })
        {
            await ConfigureLibraryAndMode(pair, libPath, mode, 0);
            await server.WaitAssertion(() => ResetNativeCounters(pair));
            await NudgeDynamics(pair, scene);
            await server.WaitRunTicks(3);

            await server.WaitAssertion(() =>
            {
                switch (mode)
                {
                    case 0:
                        Assert.That(GetBroadphaseCounter(pair, "ContactQueries"), Is.EqualTo(0));
                        break;
                    case 3:
                        Assert.That(GetBroadphaseCounter(pair, "CSharpContactQueries"), Is.GreaterThan(0));
                        Assert.That(GetBroadphaseCounter(pair, "NativeContactQueries"), Is.EqualTo(0));
                        Assert.That(GetBroadphaseCounter(pair, "Fallbacks"), Is.EqualTo(0));
                        break;
                    case 2:
                        Assert.That(GetBroadphaseCounter(pair, "NativeContactQueries"), Is.GreaterThan(0));
                        Assert.That(GetBroadphaseCounter(pair, "CSharpContactQueries"), Is.EqualTo(0));
                        Assert.That(GetBroadphaseCounter(pair, "Fallbacks"), Is.EqualTo(0));
                        break;
                    case 1:
                        Assert.That(GetBroadphaseCounter(pair, "ShadowChecks"), Is.GreaterThan(0));
                        Assert.That(GetBroadphaseCounter(pair, "ShadowMismatches"), Is.EqualTo(0));
                        Assert.That(GetBroadphaseCounter(pair, "Fallbacks"), Is.EqualTo(0));
                        break;
                }
            });
        }

        await ConfigureLibraryAndMode(pair, libPath, 0, 0);
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TestDirtyStaticTreeUsesCurrentCollisionsUntilStable()
    {
        var libPath = RequirePhysicsCoreLib();
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var scene = await CreatePhysicsScene(pair);
        await ConfigureLibraryAndMode(pair, libPath, 2, 0);
        var server = pair.Server;
        var wall = scene.Statics[0];
        var lookup = server.System<EntityLookupSystem>();
        var physics = server.System<SharedPhysicsSystem>();
        var hits = new HashSet<EntityUid>();

        bool HasWall()
        {
            hits.Clear();
            lookup.GetLocalEntitiesIntersecting(scene.GridUid,
                new Box2(new Vector2(-1f, -1f), new Vector2(14f, 2f)), hits,
                LookupFlags.Static | LookupFlags.Approximate);
            return hits.Contains(wall);
        }

        await server.WaitAssertion(() =>
        {
            Assert.That(HasWall(), Is.True);
            ResetNativeCounters(pair);
            physics.SetCanCollide(wall, false);
            Assert.That(HasWall(), Is.False);
            physics.SetCanCollide(wall, true);
            Assert.That(HasWall(), Is.True);
            Assert.That(GetBroadphaseCounter(pair, "DeferredRebuilds"), Is.GreaterThan(0));
            Assert.That(GetBroadphaseCounter(pair, "Rebuilds"), Is.Zero);
        });

        await server.WaitRunTicks(2);
        await server.WaitAssertion(() =>
        {
            Assert.That(HasWall(), Is.True);
            Assert.That(GetBroadphaseCounter(pair, "NativeBuilds"), Is.GreaterThan(0));
            Assert.That(GetBroadphaseCounter(pair, "NativeSingleQueries"), Is.GreaterThan(0));
            Assert.That(GetBroadphaseCounter(pair, "Fallbacks"), Is.Zero);
            Assert.That(GetSolverCounter(pair, "NativeIslands"), Is.Zero);
        });
        await ConfigureLibraryAndMode(pair, null, 0, 0);
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TestLargeMutatingStaticTreeDefersRebuildsAndRespectsCooldown()
    {
        var libPath = RequirePhysicsCoreLib();
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var scene = await CreatePhysicsScene(pair);
        var server = pair.Server;
        var wall = scene.Statics[0];
        var lookup = server.System<EntityLookupSystem>();
        var physics = server.System<SharedPhysicsSystem>();
        var hits = new HashSet<EntityUid>();

        bool HasWall()
        {
            hits.Clear();
            lookup.GetLocalEntitiesIntersecting(scene.GridUid,
                new Box2(new Vector2(-1f, -1f), new Vector2(14f, 2f)), hits,
                LookupFlags.Static | LookupFlags.Approximate);
            return hits.Contains(wall);
        }

        try
        {
            await ConfigureLibraryAndMode(pair, libPath, 2, 0);
            await server.WaitAssertion(() =>
            {
                server.CfgMan.SetCVar(PhysicsNativeCVars.BroadphaseRebuildLargeLeaves, 1);
                server.CfgMan.SetCVar(PhysicsNativeCVars.BroadphaseRebuildStableTicks, 6);
                server.CfgMan.SetCVar(PhysicsNativeCVars.BroadphaseRebuildCooldownTicks, 12);
                ResetNativeCounters(pair);
            });

            // Cold build populates the flat BVH immediately and records LastBuildTick.
            await server.WaitAssertion(() =>
            {
                Assert.That(HasWall(), Is.True);
                Assert.That(GetBroadphaseCounter(pair, "NativeBuilds"), Is.EqualTo(1));
                Assert.That(GetBroadphaseCounter(pair, "Rebuilds"), Is.EqualTo(1));
                Assert.That(GetBroadphaseCounter(pair, "Fallbacks"), Is.Zero);
            });

            // Active mutation stream: mutate every 3 ticks (< stableTicks = 6).
            await server.WaitAssertion(() =>
            {
                ResetNativeCounters(pair);
                physics.SetCanCollide(wall, false);
                Assert.That(HasWall(), Is.False);
                physics.SetCanCollide(wall, true);
                Assert.That(HasWall(), Is.True);
            });

            for (var i = 0; i < 3; i++)
            {
                await server.WaitRunTicks(1);
                await server.WaitAssertion(() =>
                {
                    if (i == 2)
                    {
                        physics.SetCanCollide(wall, false);
                        Assert.That(HasWall(), Is.False);
                        physics.SetCanCollide(wall, true);
                    }
                    Assert.That(HasWall(), Is.True);
                    Assert.That(GetBroadphaseCounter(pair, "Rebuilds"), Is.Zero);
                    Assert.That(GetBroadphaseCounter(pair, "Fallbacks"), Is.Zero);
                });
            }

            // Pirate: at ticks 9 and 10 the tree is stable, but the 12-tick cooldown still applies.
            for (var i = 0; i < 7; i++)
            {
                await server.WaitRunTicks(1);
                await server.WaitAssertion(() =>
                {
                    Assert.That(HasWall(), Is.True);
                    Assert.That(GetBroadphaseCounter(pair, "DeferredRebuilds"), Is.GreaterThan(0));
                    Assert.That(GetBroadphaseCounter(pair, "Rebuilds"), Is.Zero);
                    Assert.That(GetBroadphaseCounter(pair, "Fallbacks"), Is.Zero);
                });
            }

            // Stop mutating and wait past both stableTicks (6) and cooldownTicks (12).
            await server.WaitRunTicks(9);
            await server.WaitAssertion(() =>
            {
                Assert.That(HasWall(), Is.True);
                Assert.That(GetBroadphaseCounter(pair, "Rebuilds"), Is.EqualTo(1));
                Assert.That(GetBroadphaseCounter(pair, "NativeBuilds"), Is.EqualTo(1));
                Assert.That(GetBroadphaseCounter(pair, "NativeSingleQueries"), Is.GreaterThan(0));
                Assert.That(GetBroadphaseCounter(pair, "Fallbacks"), Is.Zero);
            });

            // StableTicks < 0 disables dirty rebuilds for large trees completely.
            await server.WaitAssertion(() =>
            {
                ResetNativeCounters(pair);
                server.CfgMan.SetCVar(PhysicsNativeCVars.BroadphaseRebuildStableTicks, -1);
                physics.SetCanCollide(wall, false);
                Assert.That(HasWall(), Is.False);
                physics.SetCanCollide(wall, true);
                Assert.That(HasWall(), Is.True);
            });

            await server.WaitRunTicks(15);
            await server.WaitAssertion(() =>
            {
                Assert.That(HasWall(), Is.True);
                Assert.That(GetBroadphaseCounter(pair, "DeferredRebuilds"), Is.GreaterThan(0));
                Assert.That(GetBroadphaseCounter(pair, "Rebuilds"), Is.Zero);
                Assert.That(GetBroadphaseCounter(pair, "Fallbacks"), Is.Zero);
            });
        }
        finally
        {
            await server.WaitAssertion(() =>
            {
                server.CfgMan.SetCVar(PhysicsNativeCVars.BroadphaseRebuildLargeLeaves, 512);
                server.CfgMan.SetCVar(PhysicsNativeCVars.BroadphaseRebuildStableTicks, 150);
                server.CfgMan.SetCVar(PhysicsNativeCVars.BroadphaseRebuildCooldownTicks, 450);
            });
            await ConfigureLibraryAndMode(pair, null, 0, 0);
        }

        await pair.CleanReturnAsync();
    }

    [TestCase(2)]
    [TestCase(3)]
    public async Task TestEnlargedStaticProxyInvalidatesCachedBounds(int mode)
    {
        var library = mode == 2 ? RequirePhysicsCoreLib() : null;
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var scene = await CreatePhysicsScene(pair);
        await ConfigureLibraryAndMode(pair, library, mode, 0);
        var server = pair.Server;
        var entities = server.ResolveDependency<IEntityManager>();
        var lookup = server.System<EntityLookupSystem>();

        await server.WaitAssertion(() =>
        {
            var wall = scene.Statics[0];
            var fixture = entities.GetComponent<FixturesComponent>(wall).Fixtures.Values.First(f => f.Hard);
            var proxy = fixture.Proxies[0].ProxyId;
            var tree = entities.GetComponent<BroadphaseComponent>(scene.GridUid).StaticTree.Tree;
            var original = tree.GetFatAabb(proxy)!.Value;
            var bounds = Box2.CenteredAround(original.Center + new Vector2(8f, 0f), Vector2.One);
            var hits = new HashSet<EntityUid>();
            const LookupFlags flags = LookupFlags.Static | LookupFlags.Approximate;
            ResetBroadphaseCounters(pair);
            lookup.GetLocalEntitiesIntersecting(scene.GridUid, bounds, hits, flags);
            Assert.That(hits, Does.Not.Contain(wall));
            Assert.That(GetBroadphaseCounter(pair, "SingleQueries"), Is.GreaterThan(0));

            tree.EnlargeProxy(proxy, original.Union(bounds));
            try
            {
                hits.Clear();
                lookup.GetLocalEntitiesIntersecting(scene.GridUid, bounds, hits, flags);
                Assert.That(hits, Does.Contain(wall));
            }
            finally
            {
                tree.MoveProxy(proxy, original);
            }
        });
        await ConfigureLibraryAndMode(pair, null, 0, 0);
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TestDefaultSolverMovesContactIslandBeforeLoneChunks()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        await ConfigureLibraryAndMode(pair, null, 0, 0);
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.ResolveDependency<IEntityManager>();
        var physics = server.System<SharedPhysicsSystem>();
        var transform = server.System<SharedTransformSystem>();
        var pending = new HashSet<EntityUid>();
        var moves = new List<EntityUid>();
        EntityUid left = default;
        EntityUid right = default;

        void OnMove(ref MoveEvent ev)
        {
            if (pending.Remove(ev.Sender))
                moves.Add(ev.Sender);
        }

        await server.WaitAssertion(() =>
        {
            EntityUid SpawnMovingCrate(float x)
            {
                var uid = entities.SpawnAtPosition("CrateGeneric",
                    new EntityCoordinates(map.Grid.Owner, new Vector2(x, 0.5f)));
                physics.SetLinearVelocity(uid, Vector2.UnitY);
                pending.Add(uid);
                return uid;
            }

            var maps = server.System<SharedMapSystem>();
            for (var x = 1; x <= 52; x++)
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);

            // Fill a complete 24-body chunk before the two overlapping crates.
            for (var i = 0; i < 25; i++)
                SpawnMovingCrate(2f * i + 0.5f);
            left = SpawnMovingCrate(51.2f);
            right = SpawnMovingCrate(51.8f);
            transform.OnGlobalMoveEvent += OnMove;
        });

        try
        {
            await server.WaitRunTicks(1);
        }
        finally
        {
            await server.WaitAssertion(() => transform.OnGlobalMoveEvent -= OnMove);
        }

        Assert.That(moves.Count, Is.GreaterThan(2));
        Assert.That(moves.Take(2), Is.EquivalentTo(new[] { left, right }));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TestSolverRejectsNonFiniteSliceBeforeCommit()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        await pair.Server.WaitAssertion(() =>
        {
            var system = RequireServerPhysicsSystem(pair);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var buffers = system.GetType().GetField("_soa", flags)!.GetValue(system)!;
            foreach (var method in new[] { "EnsureIslandCapacity", "EnsureBodyCapacity", "EnsureContactCapacity" })
                buffers.GetType().GetMethod(method)!.Invoke(buffers, new object[] { 2 });
            var validate = system.GetType().GetMethod("ValidSolverOutput", flags)!
                .CreateDelegate<Func<int, int, bool>>(system);

            T[] Items<T>(string name)
            {
                var field = buffers.GetType().GetField(name)!.GetValue(buffers)!;
                return GetInternalProperty<T[]>(field, "Items");
            }

            for (var i = 0; i < 2; i++)
            {
                Items<uint>("IslandBodyOffsets")[i] = (uint) i;
                Items<uint>("IslandBodyCounts")[i] = 1;
                Items<uint>("IslandContactOffsets")[i] = (uint) i;
                Items<uint>("IslandContactCounts")[i] = 1;
                Items<byte>("BodyHasParent")[i] = 1;
            }

            Assert.That(validate(0, 2), Is.True);
            Items<float>("OutSolvedAngle")[1] = float.NaN;
            Assert.That(validate(0, 1), Is.True);
            Assert.That(validate(1, 2), Is.False);
            Items<float>("OutSolvedAngle")[1] = 0;
            Items<float>("CPoint0NormalImpulse")[1] = float.PositiveInfinity;
            Assert.That(validate(0, 2), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TestSolverShadowParity()
    {
        var libPath = RequirePhysicsCoreLib();
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;

        await ConfigureLibraryAndMode(pair, libPath, 0, 0);
        var scene = await CreatePhysicsScene(pair);
        await server.WaitRunTicks(3);

        await server.WaitAssertion(() =>
        {
            Assert.That(scene.Dynamics.Sum(uid =>
                server.ResolveDependency<IEntityManager>().GetComponent<PhysicsComponent>(uid).ContactCount),
                Is.GreaterThan(0), "Solver shadow parity scene has no contacts");
        });

        await ConfigureLibraryAndMode(pair, libPath, 0, 1);
        await server.WaitAssertion(() => ResetNativeCounters(pair));
        await server.WaitRunTicks(15);

        await server.WaitAssertion(() =>
        {
            Assert.That(GetSolverCounter(pair, "ShadowChecks"), Is.GreaterThan(0));
            Assert.That(GetSolverCounter(pair, "ShadowMismatches"), Is.EqualTo(0));
            Assert.That(GetSolverCounter(pair, "Fallbacks"), Is.EqualTo(0));
            Assert.That(GetSolverCounter(pair, "NativeIslands"), Is.GreaterThan(0));
            Assert.That(GetSolverFloatCounter(pair, "MaxPosDiff"), Is.LessThanOrEqualTo(1.5e-4f));
            Assert.That(GetSolverFloatCounter(pair, "MaxAngleDiff"), Is.LessThanOrEqualTo(1.5e-4f));
            Assert.That(GetSolverFloatCounter(pair, "MaxVelDiff"), Is.LessThanOrEqualTo(1.5e-4f));
            Assert.That(GetSolverFloatCounter(pair, "MaxImpulseDiff"), Is.LessThanOrEqualTo(1.5e-4f));
        });

        await ConfigureLibraryAndMode(pair, libPath, 0, 0);
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TestSolverShadowOnRotatedGrid()
    {
        var libPath = RequirePhysicsCoreLib();
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.EntMan;
        var physics = server.System<SharedPhysicsSystem>();
        var crates = new EntityUid[2];

        await ConfigureLibraryAndMode(pair, libPath, 0, 1);
        await server.WaitAssertion(() =>
        {
            var maps = server.System<SharedMapSystem>();
            for (var x = 1; x <= 3; x++)
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);

            // Spawn on solid tiles after rotating the parent so both local positions
            // must be reconstructed from the same non-identity world transform.
            server.System<SharedTransformSystem>().SetWorldRotation(map.Grid.Owner, Angle.FromDegrees(37));
            for (var i = 0; i < crates.Length; i++)
            {
                crates[i] = entities.SpawnAtPosition("CrateGeneric",
                    new EntityCoordinates(map.Grid.Owner, new Vector2(1.5f + i * 0.75f, 0.5f)));
                physics.SetLinearVelocity(crates[i], Vector2.UnitY);
            }

            ResetSolverCounters(pair);
        });

        await server.WaitRunTicks(1);
        await server.WaitAssertion(() =>
        {
            foreach (var uid in crates)
            {
                Assert.That(entities.GetComponent<TransformComponent>(uid).ParentUid, Is.EqualTo(map.Grid.Owner));
                Assert.That(entities.GetComponent<PhysicsComponent>(uid).ContactCount, Is.Positive);
            }

            Assert.That(GetSolverCounter(pair, "ShadowChecks"), Is.Positive);
            Assert.That(GetSolverCounter(pair, "ShadowMismatches"), Is.Zero);
            Assert.That(GetSolverCounter(pair, "Fallbacks"), Is.Zero);
        });
        await ConfigureLibraryAndMode(pair, null, 0, 0);
        await pair.CleanReturnAsync();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task TestSolverModesParity(bool reverseSeedOrder)
    {
        var libPath = RequirePhysicsCoreLib();
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        const float tolerance = 1e-3f;

        List<BodyMotionState>? baseline = null;
        PhysicsScene? baselineScene = null;
        foreach (var mode in new[] { 0, 3, 2, 1 })
        {
            await ConfigureLibraryAndMode(pair, libPath, 0, mode);
            var scene = await CreatePhysicsScene(pair);
            await pair.Server.WaitAssertion(() =>
            {
                // Pirate: BuildIslands follows AwakeBodies. Deleting a scene leaves reusable
                // HashSet slots, so each solver must start from the same traversal order.
                var awake = pair.Server.System<SharedPhysicsSystem>().AwakeBodies;
                var seeds = awake.OrderBy(body => body.Owner).ToArray();
                if (reverseSeedOrder)
                    Array.Reverse(seeds);
                awake.Clear();
                awake.UnionWith(seeds);
                ResetNativeCounters(pair);
            });
            await pair.Server.WaitRunTicks(20);

            var capture = await CaptureMotionStates(pair, scene.Dynamics);
            if (mode == 0)
            {
                baseline = capture;
                baselineScene = scene;
            }
            else
            {
                Assert.That(baseline, Is.Not.Null);
                AssertMotionParity(baseline!, capture, tolerance, $"solver mode {mode}");
            }

            await pair.Server.WaitAssertion(() =>
            {
                switch (mode)
                {
                    case 0:
                        Assert.That(GetSolverCounter(pair, "SolvedIslands"), Is.EqualTo(0));
                        Assert.That(GetSolverCounter(pair, "NativeIslands"), Is.EqualTo(0));
                        Assert.That(GetSolverCounter(pair, "CSharpIslands"), Is.EqualTo(0));
                        break;
                    case 3:
                        Assert.That(GetSolverCounter(pair, "CSharpIslands"), Is.GreaterThan(0));
                        Assert.That(GetSolverCounter(pair, "NativeIslands"), Is.EqualTo(0));
                        Assert.That(GetSolverCounter(pair, "Fallbacks"), Is.EqualTo(0));
                        break;
                    case 2:
                        Assert.That(GetSolverCounter(pair, "NativeIslands"), Is.GreaterThan(0));
                        Assert.That(GetSolverCounter(pair, "CSharpIslands"), Is.EqualTo(0));
                        Assert.That(GetSolverCounter(pair, "Fallbacks"), Is.EqualTo(0));
                        break;
                    case 1:
                        Assert.That(GetSolverCounter(pair, "ShadowChecks"), Is.GreaterThan(0));
                        Assert.That(GetSolverCounter(pair, "ShadowMismatches"), Is.EqualTo(0));
                        Assert.That(GetSolverCounter(pair, "NativeIslands"), Is.GreaterThan(0));
                        Assert.That(GetSolverCounter(pair, "Fallbacks"), Is.EqualTo(0));
                        break;
                }

                pair.Server.System<SharedMapSystem>().DeleteMap(scene.MapId);
            });
        }

        if (baselineScene != null && baseline != null)
        {
            Assert.That(baseline.Count, Is.GreaterThan(0));
        }

        await ConfigureLibraryAndMode(pair, libPath, 0, 0);
        await pair.CleanReturnAsync();
    }

    [TestCase(2)]
    [TestCase(3)]
    public async Task TestUnevenSolverIslandsAcrossWorkerCounts(int mode)
    {
        var libPath = mode == 2 ? RequirePhysicsCoreLib() : null;
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        await ConfigureLibraryAndMode(pair, libPath, 0, mode);
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var physics = server.System<SharedPhysicsSystem>();
        var parallel = server.ResolveDependency<IParallelManager>();
        // Changing thread.parallel_count also changes the process-wide ThreadPool limits.
        var workerCount = parallel.GetType().GetProperty(nameof(IParallelManager.ParallelProcessCount))!;
        var original = parallel.ParallelProcessCount;
        var chains = new[] { 2, 3, 2, 21, 2, 4, 2, 3 };
        List<BodyMotionState>? baseline = null;

        await server.WaitAssertion(() =>
        {
            var maps = server.System<SharedMapSystem>();
            for (var x = 1; x <= 100; x++)
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);
        });

        try
        {
            foreach (var workers in new[] { 1, 2, 4 })
            {
                var bodies = new List<EntityUid>();
                await server.WaitAssertion(() =>
                {
                    workerCount.SetValue(parallel, workers);

                    void Spawn(float centerX)
                    {
                        var uid = server.EntMan.SpawnAtPosition("CrateGeneric",
                            new EntityCoordinates(map.Grid.Owner, new Vector2(centerX, 0.5f)));
                        physics.SetLinearVelocity(uid, Vector2.UnitY);
                        bodies.Add(uid);
                    }

                    // The long middle island needs more than the initial 16 scratch contacts.
                    var x = 0.5f;
                    foreach (var size in chains)
                    {
                        for (var i = 0; i < size; i++)
                        {
                            Spawn(x);
                            // Include both polygon skins so the actual overlap stays below LinearSlop.
                            x += 0.8f + 2f * PhysicsConstants.PolygonRadius - 0.003f;
                        }
                        x += 1.5f;
                    }
                    // A full lone chunk and a partial tail must both be committed.
                    for (var i = 0; i < 25; i++)
                        Spawn(x + 2 * i);

                    ResetSolverCounters(pair);
                });

                await server.WaitRunTicks(1);
                var result = await CaptureMotionStates(pair, bodies);
                var label = $"mode {mode}, workers {workers}";
                Assert.That(result.All(body => body.Position.Y > 0.5f), Is.True, label);
                Assert.That(result.Take(chains.Sum()).All(body => body.ContactCount > 0), Is.True, label);
                if (baseline == null)
                    baseline = result;
                else
                    AssertMotionParity(baseline, result, 1e-3f, label);

                await server.WaitAssertion(() =>
                {
                    var backend = mode == 2 ? "NativeIslands" : "CSharpIslands";
                    Assert.That(GetSolverCounter(pair, backend), Is.GreaterThanOrEqualTo(chains.Length + 2), label);
                    Assert.That(GetSolverCounter(pair, "Fallbacks"), Is.Zero, label);
                    for (var i = bodies.Count - 1; i >= 0; i--)
                        server.EntMan.DeleteEntity(bodies[i]);
                });
            }
        }
        finally
        {
            await server.WaitAssertion(() => workerCount.SetValue(parallel, original));
        }

        await ConfigureLibraryAndMode(pair, null, 0, 0);
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TestGracefulFallbackAndRuntimeToggle()
    {
        var libPath = RequirePhysicsCoreLib();
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var missingPath = Path.Combine(Path.GetTempPath(), $"missing_physics_core_{Guid.NewGuid():N}{Path.GetExtension(libPath)}");

        // Missing library: modes 1/2 must warn/fallback and continue using the baseline.
        await ConfigureLibraryAndMode(pair, missingPath, 2, 2);
        var fallbackScene = await CreatePhysicsScene(pair);
        await server.WaitAssertion(() => ResetNativeCounters(pair));
        await server.WaitRunTicks(8);

        await server.WaitAssertion(() =>
        {
            Assert.That(GetBroadphaseCounter(pair, "Fallbacks"), Is.GreaterThan(0));
            Assert.That(GetSolverCounter(pair, "Fallbacks"), Is.GreaterThan(0));
            Assert.That(fallbackScene.Dynamics.Sum(uid =>
                entMan.GetComponent<PhysicsComponent>(uid).ContactCount), Is.GreaterThan(0));
        });

        var fallbackQueries = await RunQuerySuite(pair, fallbackScene);
        Assert.That(fallbackQueries.Values.Any(v => v.Count > 0), Is.True,
            "Entity lookup queries should still work when native library is missing");

        // Mode 3 C# control must not require the native library.
        await ConfigureLibraryAndMode(pair, missingPath, 3, 3);
        await server.WaitAssertion(() => ResetNativeCounters(pair));
        await NudgeDynamics(pair, fallbackScene);
        await server.WaitRunTicks(4);
        await server.WaitAssertion(() =>
        {
            Assert.That(GetBroadphaseCounter(pair, "CSharpBuilds"), Is.GreaterThan(0));
            Assert.That(GetBroadphaseCounter(pair, "Fallbacks"), Is.EqualTo(0));
            Assert.That(GetSolverCounter(pair, "CSharpIslands"), Is.GreaterThan(0));
        });

        // Valid library: load and exercise every backend plus runtime toggles.
        await ConfigureLibraryAndMode(pair, libPath, 2, 2);
        await server.WaitAssertion(() => ResetNativeCounters(pair));
        await NudgeDynamics(pair, fallbackScene);
        await server.WaitRunTicks(4);
        await server.WaitAssertion(() =>
        {
            Assert.That(GetBroadphaseCounter(pair, "NativeBuilds"), Is.GreaterThan(0));
            Assert.That(GetBroadphaseCounter(pair, "NativeContactQueries"), Is.GreaterThan(0));
            Assert.That(GetBroadphaseCounter(pair, "Fallbacks"), Is.EqualTo(0));
            Assert.That(GetSolverCounter(pair, "NativeIslands"), Is.GreaterThan(0));
            Assert.That(GetSolverCounter(pair, "Fallbacks"), Is.EqualTo(0));
        });

        foreach (var mode in new[] { 3, 1, 2, 0 })
        {
            await ConfigureLibraryAndMode(pair, libPath, mode, mode);
            await server.WaitAssertion(() => ResetNativeCounters(pair));
            await NudgeDynamics(pair, fallbackScene);
            await server.WaitRunTicks(3);

            await server.WaitAssertion(() =>
            {
                if (mode == 1)
                {
                    Assert.That(GetBroadphaseCounter(pair, "ShadowChecks"), Is.GreaterThan(0));
                    Assert.That(GetBroadphaseCounter(pair, "ShadowMismatches"), Is.EqualTo(0));
                    Assert.That(GetSolverCounter(pair, "ShadowChecks"), Is.GreaterThan(0));
                    Assert.That(GetSolverCounter(pair, "ShadowMismatches"), Is.EqualTo(0));
                    Assert.That(GetBroadphaseCounter(pair, "Fallbacks"), Is.EqualTo(0));
                    Assert.That(GetSolverCounter(pair, "Fallbacks"), Is.EqualTo(0));
                }
                else if (mode == 3)
                {
                    Assert.That(GetBroadphaseCounter(pair, "CSharpBuilds"), Is.GreaterThan(0));
                    Assert.That(GetSolverCounter(pair, "CSharpIslands"), Is.GreaterThan(0));
                    Assert.That(GetBroadphaseCounter(pair, "Fallbacks"), Is.EqualTo(0));
                    Assert.That(GetSolverCounter(pair, "Fallbacks"), Is.EqualTo(0));
                }
                else if (mode == 2)
                {
                    Assert.That(GetBroadphaseCounter(pair, "NativeBuilds"), Is.GreaterThan(0));
                    Assert.That(GetSolverCounter(pair, "NativeIslands"), Is.GreaterThan(0));
                    Assert.That(GetBroadphaseCounter(pair, "Fallbacks"), Is.EqualTo(0));
                    Assert.That(GetSolverCounter(pair, "Fallbacks"), Is.EqualTo(0));
                }
                else
                {
                    Assert.That(GetBroadphaseCounter(pair, "SingleQueries"), Is.EqualTo(0));
                    Assert.That(GetBroadphaseCounter(pair, "ContactQueries"), Is.EqualTo(0));
                    Assert.That(GetSolverCounter(pair, "SolvedIslands"), Is.EqualTo(0));
                }
            });
        }

        await ConfigureLibraryAndMode(pair, null, 0, 0);
        await pair.CleanReturnAsync();
    }

    private static EntityLookupSystem? _reentrantLookup;
    private static EntityUid _reentrantGrid;
    private static Box2 _reentrantBounds;
    private static int _reentrantNestedHits;

    private static bool ReentrantFixtureCallback(
        ref int outerCount,
        in Robust.Shared.Physics.Dynamics.FixtureProxy value)
    {
        outerCount++;
        if (outerCount == 1 && _reentrantLookup != null)
        {
            var nested = new HashSet<EntityUid>();
            _reentrantLookup.GetLocalEntitiesIntersecting(_reentrantGrid, _reentrantBounds, nested,
                LookupFlags.Static | LookupFlags.StaticSundries);
            _reentrantNestedHits = nested.Count;
        }

        return true;
    }

    [Test]
    public async Task TestConcurrentStaticQueriesAndContactsNoCorruption()
    {
        var libPath = RequirePhysicsCoreLib();
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapSys = server.System<SharedMapSystem>();
        var physicsSys = server.System<SharedPhysicsSystem>();
        var lookup = entMan.System<EntityLookupSystem>();

        var scene = await CreatePhysicsScene(pair, width: 16, height: 10);
        var bounds = new Box2(new Vector2(-1f, -1f), new Vector2(17f, 5f));

        // Capture mode 0 reference query results before exercising cold concurrent rebuilds.
        await ConfigureLibraryAndMode(pair, libPath, 0, 0);
        var baselineQueries = await RunQuerySuite(pair, scene);

        // Phase A: cold concurrent lookups + re-entrant callback + exact parity against mode 0.
        foreach (var mode in new[] { 2, 1, 3 })
        {
            await ConfigureLibraryAndMode(pair, libPath, mode, mode);
            await server.WaitAssertion(() => ResetNativeCounters(pair));

            await server.WaitAssertion(() =>
            {
                Parallel.For(0, 8, i =>
                {
                    var localSet = new HashSet<EntityUid>();
                    var localBounds = new Box2(
                        new Vector2(i * 1.25f, -0.5f),
                        new Vector2(i * 1.25f + 4.0f, 3.5f));
                    lookup.GetLocalEntitiesIntersecting(
                        scene.GridUid,
                        localBounds,
                        localSet,
                        LookupFlags.Dynamic | LookupFlags.Static | LookupFlags.StaticSundries);
                    Assert.That(localSet.Count, Is.GreaterThanOrEqualTo(0));
                });

                // Exercise re-entrancy on the main thread: nested EntityLookup inside QueryStaticTree callback.
                var nativeBp = RequireNativeBroadphase(pair);
                var bpComp = entMan.GetComponent<BroadphaseComponent>(scene.GridUid);
                var queryMethod = nativeBp.GetType()
                    .GetMethod("QueryStaticTree", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
                    .MakeGenericMethod(typeof(int));
                var callbackType = queryMethod.GetParameters()[5].ParameterType;
                var callbackDel = Delegate.CreateDelegate(
                    callbackType,
                    typeof(PhysicsNativeParityTest).GetMethod(
                        nameof(ReentrantFixtureCallback),
                        BindingFlags.Static | BindingFlags.NonPublic)!);

                _reentrantLookup = lookup;
                _reentrantGrid = scene.GridUid;
                _reentrantBounds = bounds;
                _reentrantNestedHits = 0;
                try
                {
                    var args = new object?[] { scene.GridUid, bpComp.StaticTree.Tree, bounds, true, 0, callbackDel };
                    var ok = (bool) queryMethod.Invoke(nativeBp, args)!;
                    Assert.That(ok, Is.True, $"mode {mode}: re-entrant QueryStaticTree returned false");
                    Assert.That((int) args[4]!, Is.GreaterThan(0), $"mode {mode}: outer QueryStaticTree hit nothing");
                    Assert.That(_reentrantNestedHits, Is.GreaterThan(0), $"mode {mode}: nested lookup hit nothing");
                }
                finally
                {
                    _reentrantLookup = null;
                }
            });

            var modeQueries = await RunQuerySuite(pair, scene);
            AssertQueryResultsEqual(baselineQueries, modeQueries, $"concurrent-mode-{mode}");
        }

        // Phase B: 15 ticks with dynamic contacts, static spawn/delete, SetHard, and concurrent lookups.
        foreach (var mode in new[] { 2, 1, 3 })
        {
            await ConfigureLibraryAndMode(pair, libPath, mode, mode);
            await server.WaitAssertion(() => ResetNativeCounters(pair));
            await NudgeDynamics(pair, scene);

            for (var tick = 0; tick < 15; tick++)
            {
                await server.WaitAssertion(() =>
                {
                    EntityUid tempWall = default;
                    if (tick % 3 == 0)
                    {
                        var coord = mapSys.GridTileToLocal(scene.GridUid, scene.Grid, new Vector2i(6, 2));
                        tempWall = entMan.SpawnAtPosition("WallSolid", coord);
                    }
                    else if (tick % 3 == 1 && scene.Statics.Count > 0)
                    {
                        var target = scene.Statics[0];
                        var fixtures = entMan.GetComponent<FixturesComponent>(target);
                        var first = fixtures.Fixtures.Values.First();
                        physicsSys.SetHard(target, first, !first.Hard, fixtures);
                    }

                    Parallel.For(0, 8, i =>
                    {
                        var localSet = new HashSet<EntityUid>();
                        lookup.GetLocalEntitiesIntersecting(
                            scene.GridUid,
                            bounds,
                            localSet,
                            LookupFlags.Dynamic | LookupFlags.Static | LookupFlags.StaticSundries);
                    });

                    if (tempWall != default && entMan.EntityExists(tempWall))
                        entMan.DeleteEntity(tempWall);
                });

                if (tick % 5 == 4)
                    await NudgeDynamics(pair, scene);

                await server.WaitRunTicks(1);
            }

            await server.WaitAssertion(() =>
            {
                Assert.That(GetBroadphaseCounter(pair, "Fallbacks"), Is.EqualTo(0),
                    $"mode {mode}: unexpected broadphase fallbacks");
                Assert.That(GetSolverCounter(pair, "Fallbacks"), Is.EqualTo(0),
                    $"mode {mode}: unexpected solver fallbacks");
                if (mode == 1)
                {
                    Assert.That(GetBroadphaseCounter(pair, "ShadowMismatches"), Is.EqualTo(0),
                        "mode 1: broadphase shadow mismatch under concurrency");
                    Assert.That(GetSolverCounter(pair, "ShadowMismatches"), Is.EqualTo(0),
                        "mode 1: solver shadow mismatch under concurrency");
                }

                var totalContacts = scene.Dynamics.Sum(uid => entMan.GetComponent<PhysicsComponent>(uid).ContactCount);
                Assert.That(totalContacts, Is.GreaterThan(0), $"mode {mode}: expected active contacts");
            });
        }

        await ConfigureLibraryAndMode(pair, null, 0, 0);
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TestBroadphaseShutdownDisposesCachedTrees()
    {
        var libPath = RequirePhysicsCoreLib();
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapSys = server.System<SharedMapSystem>();
        var physicsSys = server.System<SharedPhysicsSystem>();
        var lookup = entMan.System<EntityLookupSystem>();

        await ConfigureLibraryAndMode(pair, libPath, 2, 2);

        int initialFixtureCount = 0;
        int initialUidCount = 0;
        EntityUid tempMap = default;
        EntityUid tempGrid = default;

        await server.WaitAssertion(() =>
        {
            var nativeBp = RequireNativeBroadphase(pair);
            initialFixtureCount = GetInternalProperty<int>(nativeBp, "CachedFixtureTreeCount");
            initialUidCount = GetInternalProperty<int>(nativeBp, "CachedUidTreeCount");

            tempMap = mapSys.CreateMap(out var mapId);
            var grid = mapSys.CreateGridEntity(mapId);
            tempGrid = grid.Owner;

            for (var x = 0; x < 4; x++)
                mapSys.SetTile(tempGrid, grid.Comp, new Vector2i(x, 0), new Tile(1));

            for (var x = 0; x < 3; x++)
            {
                var coord = mapSys.GridTileToLocal(tempGrid, grid.Comp, new Vector2i(x, 0));
                entMan.SpawnAtPosition("WallSolid", coord);
            }

            var sundry = entMan.SpawnAtPosition("WallSolid",
                mapSys.GridTileToLocal(tempGrid, grid.Comp, new Vector2i(3, 0)));
            physicsSys.SetCanCollide(sundry, false);

            var set = new HashSet<EntityUid>();
            lookup.GetLocalEntitiesIntersecting(
                tempGrid,
                new Box2(new Vector2(-1f, -1f), new Vector2(5f, 2f)),
                set,
                LookupFlags.Static | LookupFlags.StaticSundries);

            Assert.That(GetInternalProperty<int>(nativeBp, "CachedFixtureTreeCount"),
                Is.GreaterThan(initialFixtureCount),
                "Expected StaticTree to be cached after lookup");
            Assert.That(GetInternalProperty<int>(nativeBp, "CachedUidTreeCount"),
                Is.GreaterThan(initialUidCount),
                "Expected StaticSundriesTree to be cached after lookup");
        });

        await server.WaitAssertion(() =>
        {
            entMan.DeleteEntity(tempGrid);
            entMan.DeleteEntity(tempMap);
        });

        await server.WaitRunTicks(2);

        await server.WaitAssertion(() =>
        {
            var nativeBp = RequireNativeBroadphase(pair);
            Assert.That(GetInternalProperty<int>(nativeBp, "CachedFixtureTreeCount"),
                Is.EqualTo(initialFixtureCount),
                "Cached StaticTree was not evicted on broadphase shutdown");
            Assert.That(GetInternalProperty<int>(nativeBp, "CachedUidTreeCount"),
                Is.EqualTo(initialUidCount),
                "Cached StaticSundriesTree was not evicted on broadphase shutdown");
        });

        await ConfigureLibraryAndMode(pair, null, 0, 0);
        await pair.CleanReturnAsync();
    }
}

[RegisterComponent]
public sealed partial class TestDisableOnSensorExitComponent : Component
{
    public EntityUid Target;
}
