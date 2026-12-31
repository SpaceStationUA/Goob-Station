// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Content.IntegrationTests;
using Content.Server.Atmos.Components;
using Content.Shared.Maps;
using Content.Shared.Movement.Components;
using Content.Shared.NPC.Components;
using Content.Shared.Nutrition.Components;
using Content.Shared.Warps;
using Robust.Server.GameObjects;
using Robust.Server.Physics;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Dynamics;
using Robust.Shared.Physics.Dynamics.Contacts;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Random;
using Robust.Shared.Threading;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using Robust.UnitTesting.Pool;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Content.Benchmarks;

/// <summary>
/// Headless Phase 0 profiler for PhysicsSystem's exact internal phases plus
/// EntityLookupSystem spatial queries on Maps/_Goobstation/delta.yml.
/// Leaves RobustToolbox and Content.Server untouched.
/// </summary>
public static class PhysicsQuickBench
{
    private const int DefaultWarmupTicks = 40;
    private const int DefaultMeasureTicks = 120;
    private const int DefaultSeed = 42;
    private const int TargetMinTickrate = 20;
    private const int ControlTicks = 60;

    private static readonly int MobCount = Environment.GetEnvironmentVariable("DENSE") == "1" ? 220 : 110;
    private static readonly int LooseItemCount = Environment.GetEnvironmentVariable("DENSE") == "1" ? 320 : 160;
    private static readonly int ClusterCount = Environment.GetEnvironmentVariable("DENSE") == "1" ? 12 : 3;
    private const int ClusterBodies = 8;

    private const int UntypedQueriesPerTick = 40;
    private const int FactionQueriesPerTick = 30;
    private const int EdibleQueriesPerTick = 30;
    private const float UntypedRange = 0.6f;
    private const float TypedRange = 8.0f;

    private const int FloorSampleCap = 20000;

    private static readonly string[] PhaseNames =
    {
        "PreSolve",
        "Broadphase",
        "Collide",
        "Solve",
        "AfterSolve",
        "Total (sum)",
    };

    private static readonly string[] MobProtos = { "MobHuman", "MobCockroach" };
    private static readonly string[] LooseItemProtos = { "CrateGeneric", "AirCanister", "FoodApple" };

    private delegate void RefEventDelegate<T>(ref T ev) where T : struct;

    private static string ResolveMapPath(string mapArg) => mapArg switch
    {
        "box" => "Maps/_Goobstation/box.yml",
        "saltern" => "Maps/_Pirate/saltern.yml",
        "delta" => "Maps/_Goobstation/delta.yml",
        "fland" => "Maps/_Goobstation/fland.yml",
        _ => mapArg,
    };

    private static int GetEnvInt(string name, int fallback)
    {
        var raw = Environment.GetEnvironmentVariable(name);
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var val) && val > 0
            ? val
            : fallback;
    }

    private static int? GetEnvOptionalNonNegInt(string name)
    {
        var raw = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var val) && val >= 0
            ? val
            : null;
    }

    private static double TicksToUs(long ticks) => ticks * 1_000_000.0 / Stopwatch.Frequency;

    private static double Percentile(double[] sorted, double p)
    {
        if (sorted.Length == 0)
            return 0.0;

        var idx = (int) Math.Ceiling(p * sorted.Length) - 1;
        idx = Math.Clamp(idx, 0, sorted.Length - 1);
        return sorted[idx];
    }

    private sealed class BenchStats
    {
        public string Name { get; }
        public double[] Samples { get; }
        public long TotalAlloc { get; }
        public double Mean { get; }
        public double P50 { get; }
        public double P95 { get; }
        public double P99 { get; }
        public double Max { get; }
        public double AllocPerTick => Samples.Length > 0 ? (double) TotalAlloc / Samples.Length : 0.0;

        public BenchStats(string name, double[] samples, long totalAlloc)
        {
            Name = name;
            Samples = samples;
            TotalAlloc = totalAlloc;
            var sorted = (double[]) samples.Clone();
            Array.Sort(sorted);
            Mean = sorted.Length > 0 ? sorted.Average() : 0.0;
            P50 = Percentile(sorted, 0.50);
            P95 = Percentile(sorted, 0.95);
            P99 = Percentile(sorted, 0.99);
            Max = sorted.Length > 0 ? sorted[^1] : 0.0;
        }
    }

    private readonly record struct ConfigSpec(
        int Index,
        string Label,
        int TickRate,
        int Threads,
        float Dt,
        int ExpectedSubsteps);

    private readonly record struct SceneSnapshot(
        int TotalPhysics,
        int AwakeBodies,
        int ActiveContacts,
        int MoveBufferCount,
        int StaticTree,
        int DynamicTree,
        int SundriesTree,
        int StaticSundriesTree,
        EntityUid BroadphaseOwner);

    private sealed class BodyEntry
    {
        public EntityUid Uid;
        public PhysicsComponent Phys = default!;
        public InputMoverComponent? Mover;
        public EntityCoordinates InitialCoords;
        public bool IsMob;
        public bool IsCluster;
        public Vector2 ClusterCenterWorld;
        public float BaseAngle;
        public float TurnRate;
        public float BaseSpeed;
        public float Phase;
    }

    private sealed class ConfigResult
    {
        public ConfigSpec Spec;
        public BenchStats[] PhaseStats = Array.Empty<BenchStats>();
        public BenchStats ControlStats = default!;
        public SceneSnapshot Before;
        public SceneSnapshot After;
        public int SubstepsActual;
        public int ParallelActual;
        public int TickRateActual;
        public double AwakeMin;
        public double AwakeAvg;
        public double AwakeMax;
        public double ContactMin;
        public double ContactAvg;
        public double ContactMax;
        public double MoveBufferPerSubstep;
        public double WallMsPerTick;
        public double ProcessCpuMsPerTick;
        public double TotalGcBytesPerTick;
    }

    private sealed class QueryStatsResult
    {
        public BenchStats[] Stats = Array.Empty<BenchStats>();
        public long[] Hits = Array.Empty<long>();
        public long[] QueryCounts = Array.Empty<long>();
        public string[] Labels = Array.Empty<string>();
    }

    private sealed class PhysicsHarness
    {
        public readonly IGameTiming Timing;
        public readonly SharedPhysicsSystem PhysicsSys;
        public readonly Action FindNewContacts;
        public readonly Action CollideContacts;
        public readonly Action<float, bool> Step;
        public readonly RefEventDelegate<PhysicsUpdateBeforeSolveEvent> RaiseBefore;
        public readonly RefEventDelegate<PhysicsUpdateAfterSolveEvent> RaiseAfter;
        public readonly Action<float> ControlUpdate;
        public readonly ICollection<FixtureProxy> MoveBuffer;
        public readonly Func<int> GetContactCount;
        public readonly Func<int> GetSubsteps;

        public PhysicsHarness(IEntityManager entMan, IGameTiming timing)
        {
            Timing = timing;
            PhysicsSys = entMan.System<SharedPhysicsSystem>();
            var broadphase = entMan.System<SharedBroadphaseSystem>();

            const BindingFlags instanceNonPublic = BindingFlags.Instance | BindingFlags.NonPublic;
            const BindingFlags instancePublic = BindingFlags.Instance | BindingFlags.Public;

            var findNewContactsMethod = typeof(SharedBroadphaseSystem).GetMethod("FindNewContacts", instanceNonPublic)
                                        ?? throw new InvalidOperationException("SharedBroadphaseSystem.FindNewContacts not found");
            FindNewContacts = (Action) Delegate.CreateDelegate(typeof(Action), broadphase, findNewContactsMethod);

            var collideMethod = typeof(SharedPhysicsSystem).GetMethod("CollideContacts", instanceNonPublic)
                                ?? throw new InvalidOperationException("SharedPhysicsSystem.CollideContacts not found");
            CollideContacts = (Action) Delegate.CreateDelegate(typeof(Action), PhysicsSys, collideMethod);

            var stepMethod = typeof(SharedPhysicsSystem).GetMethod("Step", instancePublic)
                             ?? throw new InvalidOperationException("SharedPhysicsSystem.Step not found");
            Step = (Action<float, bool>) Delegate.CreateDelegate(typeof(Action<float, bool>), PhysicsSys, stepMethod);

            var raiseGeneric = typeof(EntitySystem)
                .GetMethods(instanceNonPublic)
                .Single(m =>
                {
                    if (m.Name != "RaiseLocalEvent" || !m.IsGenericMethodDefinition)
                        return false;
                    var ga = m.GetGenericArguments();
                    var ps = m.GetParameters();
                    return ga.Length == 1 && ps.Length == 1 && ps[0].ParameterType.IsByRef;
                });

            var raiseBeforeMethod = raiseGeneric.MakeGenericMethod(typeof(PhysicsUpdateBeforeSolveEvent));
            RaiseBefore = (RefEventDelegate<PhysicsUpdateBeforeSolveEvent>) Delegate.CreateDelegate(
                typeof(RefEventDelegate<PhysicsUpdateBeforeSolveEvent>), PhysicsSys, raiseBeforeMethod);

            var raiseAfterMethod = raiseGeneric.MakeGenericMethod(typeof(PhysicsUpdateAfterSolveEvent));
            RaiseAfter = (RefEventDelegate<PhysicsUpdateAfterSolveEvent>) Delegate.CreateDelegate(
                typeof(RefEventDelegate<PhysicsUpdateAfterSolveEvent>), PhysicsSys, raiseAfterMethod);

            ControlUpdate = PhysicsSys.Update;

            var moveBufferField = typeof(SharedPhysicsSystem).GetField("MoveBuffer", instanceNonPublic)
                                  ?? throw new InvalidOperationException("SharedPhysicsSystem.MoveBuffer not found");
            MoveBuffer = (ICollection<FixtureProxy>) moveBufferField.GetValue(PhysicsSys)!;

            var contactCountProp = typeof(SharedPhysicsSystem).GetProperty("ContactCount", instanceNonPublic)
                                   ?? throw new InvalidOperationException("SharedPhysicsSystem.ContactCount not found");
            GetContactCount = (Func<int>) Delegate.CreateDelegate(
                typeof(Func<int>), PhysicsSys, contactCountProp.GetGetMethod(true)!);

            var substepsField = typeof(SharedPhysicsSystem).GetField("_substeps", instanceNonPublic)
                                ?? throw new InvalidOperationException("SharedPhysicsSystem._substeps not found");
            GetSubsteps = () => (int) substepsField.GetValue(PhysicsSys)!;
        }

        public void RunManualTick(float dt, int substeps, double[][]? phaseSamples, long[]? allocTotals, int sampleIndex, ref double moveBufferSum)
        {
            var frameTime = dt / substeps;
            var preUs = 0.0;
            var broadUs = 0.0;
            var collideUs = 0.0;
            var solveUs = 0.0;
            var afterUs = 0.0;
            long preAlloc = 0;
            long broadAlloc = 0;
            long collideAlloc = 0;
            long solveAlloc = 0;
            long afterAlloc = 0;

            var effectiveCurTime = Timing.CurTime;
            PhysicsSys.EffectiveCurTime = effectiveCurTime;
            for (var s = 0; s < substeps; s++)
            {
                var updateBeforeSolve = new PhysicsUpdateBeforeSolveEvent(false, frameTime);

                var a0 = GC.GetAllocatedBytesForCurrentThread();
                var t0 = Stopwatch.GetTimestamp();
                RaiseBefore(ref updateBeforeSolve);
                var t1 = Stopwatch.GetTimestamp();
                var a1 = GC.GetAllocatedBytesForCurrentThread();
                preUs += TicksToUs(t1 - t0);
                preAlloc += Math.Max(0, a1 - a0);

                if (sampleIndex >= 0)
                    moveBufferSum += MoveBuffer.Count;

                a0 = GC.GetAllocatedBytesForCurrentThread();
                t0 = Stopwatch.GetTimestamp();
                FindNewContacts();
                t1 = Stopwatch.GetTimestamp();
                a1 = GC.GetAllocatedBytesForCurrentThread();
                broadUs += TicksToUs(t1 - t0);
                broadAlloc += Math.Max(0, a1 - a0);

                a0 = GC.GetAllocatedBytesForCurrentThread();
                t0 = Stopwatch.GetTimestamp();
                CollideContacts();
                t1 = Stopwatch.GetTimestamp();
                a1 = GC.GetAllocatedBytesForCurrentThread();
                collideUs += TicksToUs(t1 - t0);
                collideAlloc += Math.Max(0, a1 - a0);

                a0 = GC.GetAllocatedBytesForCurrentThread();
                t0 = Stopwatch.GetTimestamp();
                Step(frameTime, false);
                t1 = Stopwatch.GetTimestamp();
                a1 = GC.GetAllocatedBytesForCurrentThread();
                solveUs += TicksToUs(t1 - t0);
                solveAlloc += Math.Max(0, a1 - a0);

                var updateAfterSolve = new PhysicsUpdateAfterSolveEvent(false, frameTime);
                a0 = GC.GetAllocatedBytesForCurrentThread();
                t0 = Stopwatch.GetTimestamp();
                RaiseAfter(ref updateAfterSolve);
                t1 = Stopwatch.GetTimestamp();
                a1 = GC.GetAllocatedBytesForCurrentThread();
                afterUs += TicksToUs(t1 - t0);
                afterAlloc += Math.Max(0, a1 - a0);

                effectiveCurTime += TimeSpan.FromSeconds(frameTime);
                PhysicsSys.EffectiveCurTime = effectiveCurTime;
            }

            PhysicsSys.EffectiveCurTime = null;

            if (sampleIndex < 0 || phaseSamples == null || allocTotals == null)
                return;

            phaseSamples[0][sampleIndex] = preUs;
            phaseSamples[1][sampleIndex] = broadUs;
            phaseSamples[2][sampleIndex] = collideUs;
            phaseSamples[3][sampleIndex] = solveUs;
            phaseSamples[4][sampleIndex] = afterUs;
            phaseSamples[5][sampleIndex] = preUs + broadUs + collideUs + solveUs + afterUs;

            allocTotals[0] += preAlloc;
            allocTotals[1] += broadAlloc;
            allocTotals[2] += collideAlloc;
            allocTotals[3] += solveAlloc;
            allocTotals[4] += afterAlloc;
            allocTotals[5] += preAlloc + broadAlloc + collideAlloc + solveAlloc + afterAlloc;
        }
    }

    private const int SubProfileDefaultWarmup = 40;
    private const int SubProfileDefaultIters = 80;
    private const int SubProfileControlTicks = 60;
    private const int PartCWarmupTicks = 40;
    private const int PartCIters = 120;
    private const int PartCQueriesPerTick = 30;
    private const float PartCRange = 8.0f;
    private const float PartCArea = 256.0f;
    private const float StateParityTolerance = 1e-4f;
    private const byte PairFlagWakeBit = 1 << 0;
    private const byte PairFlagGridBit = 1 << 1;

    private static readonly string[] SolveSubphaseNames =
    {
        "BuildIslands",
        "Prep",
        "ParallelMath",
        "UpdateBodies",
        "SleepBodies",
        "Return+Cleanup",
    };

    private static readonly string[] BroadphaseSubphaseNames =
    {
        "GridAndCopy",
        "ParallelQuery",
        "AddPairs",
    };

    private delegate void IslandInDelegate(in SharedPhysicsSystem.IslandData island);

    private delegate void UpdateBodiesDelegate(
        in SharedPhysicsSystem.IslandData island,
        Vector2[] positions,
        float[] angles,
        Vector2[] linearVelocities,
        float[] angularVelocities);

    private delegate void SleepBodiesDelegate(in SharedPhysicsSystem.IslandData island, bool[] sleepStatus);

    private delegate void ProcessPairsDelegate(SharedPhysicsSystem physics, object pairsList);

    private sealed class SubPhaseStats
    {
        public string Name { get; }
        public double[] Samples { get; }
        public long CurAllocTotal { get; }
        public long AllAllocTotal { get; }
        public double Mean { get; }
        public double P50 { get; }
        public double P95 { get; }
        public double P99 { get; }
        public double Max { get; }
        public double CurAllocPerTick => Samples.Length > 0 ? (double) CurAllocTotal / Samples.Length : 0.0;
        public double AllAllocPerTick => Samples.Length > 0 ? (double) AllAllocTotal / Samples.Length : 0.0;

        public SubPhaseStats(string name, double[] samples, long curAllocTotal, long allAllocTotal)
        {
            Name = name;
            Samples = samples;
            CurAllocTotal = curAllocTotal;
            AllAllocTotal = allAllocTotal;
            var sorted = (double[]) samples.Clone();
            Array.Sort(sorted);
            Mean = sorted.Length > 0 ? sorted.Average() : 0.0;
            P50 = Percentile(sorted, 0.50);
            P95 = Percentile(sorted, 0.95);
            P99 = Percentile(sorted, 0.99);
            Max = sorted.Length > 0 ? sorted[^1] : 0.0;
        }
    }

    private static FieldInfo RequireField(Type type, string name) =>
        type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException($"{type.FullName}.{name} field not found");

    private static MethodInfo RequireMethod(Type type, string name) =>
        type.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException($"{type.FullName}.{name} method not found");

    private static Func<object, T> CompileFieldGetter<T>(Type declaringType, string fieldName)
    {
        var field = RequireField(declaringType, fieldName);
        var obj = Expression.Parameter(typeof(object), "obj");
        var access = Expression.Field(Expression.Convert(obj, declaringType), field);
        return Expression.Lambda<Func<object, T>>(access, obj).Compile();
    }

    private static Action<object, T> CompileFieldSetter<T>(Type declaringType, string fieldName)
    {
        var field = RequireField(declaringType, fieldName);
        var obj = Expression.Parameter(typeof(object), "obj");
        var value = Expression.Parameter(typeof(T), "value");
        var assign = Expression.Assign(Expression.Field(Expression.Convert(obj, declaringType), field), value);
        var body = Expression.Block(typeof(void), assign);
        return Expression.Lambda<Action<object, T>>(body, obj, value).Compile();
    }

    private static Func<SharedPhysicsSystem, T> CompileSystemFieldGetter<T>(string fieldName)
    {
        var field = RequireField(typeof(SharedPhysicsSystem), fieldName);
        var system = Expression.Parameter(typeof(SharedPhysicsSystem), "system");
        var access = Expression.Field(system, field);
        return Expression.Lambda<Func<SharedPhysicsSystem, T>>(access, system).Compile();
    }

    private static Action<SharedPhysicsSystem, T> CompileSystemFieldSetter<T>(string fieldName)
    {
        var field = RequireField(typeof(SharedPhysicsSystem), fieldName);
        var system = Expression.Parameter(typeof(SharedPhysicsSystem), "system");
        var value = Expression.Parameter(typeof(T), "value");
        var assign = Expression.Assign(Expression.Field(system, field), value);
        var body = Expression.Block(typeof(void), assign);
        return Expression.Lambda<Action<SharedPhysicsSystem, T>>(body, system, value).Compile();
    }

    private static Action<PhysicsComponent, T> CompilePhysicsFieldSetter<T>(string fieldName)
    {
        var field = RequireField(typeof(PhysicsComponent), fieldName);
        var body = Expression.Parameter(typeof(PhysicsComponent), "body");
        var value = Expression.Parameter(typeof(T), "value");
        var assign = Expression.Assign(Expression.Field(body, field), value);
        var block = Expression.Block(typeof(void), assign);
        return Expression.Lambda<Action<PhysicsComponent, T>>(block, body, value).Compile();
    }

    private static Func<PhysicsComponent, T> CompilePhysicsFieldGetter<T>(string fieldName)
    {
        var field = RequireField(typeof(PhysicsComponent), fieldName);
        var body = Expression.Parameter(typeof(PhysicsComponent), "body");
        var access = Expression.Field(body, field);
        return Expression.Lambda<Func<PhysicsComponent, T>>(access, body).Compile();
    }

    private sealed class SubProfileAccess
    {
        public readonly SharedPhysicsSystem Physics;
        public readonly SharedBroadphaseSystem Broadphase;
        public readonly List<SharedPhysicsSystem.IslandData> Islands;
        public readonly LinkedList<Contact> ActiveContacts;
        public readonly object SolveJob;
        public readonly IParallelRobustJob SolveJobInterface;
        public readonly Action<int> SolveJobEnsureCapacity;
        public readonly Action<object, SharedPhysicsSystem> SolveJobSetSystem;
        public readonly Action<object, SolverData> SolveJobSetData;
        public readonly Action<object, bool> SolveJobSetPrediction;
        public readonly Func<object, Vector2[]> GetSolvedPositions;
        public readonly Func<object, float[]> GetSolvedAngles;
        public readonly Func<object, Vector2[]> GetLinearVelocities;
        public readonly Func<object, float[]> GetAngularVelocities;
        public readonly Func<object, bool[]> GetSleepStatus;
        public readonly Action<bool> BuildIslands;
        public readonly Action<List<Entity<PhysicsComponent, TransformComponent>>> UpdateLerpData;
        public readonly IslandInDelegate ReturnIsland;
        public readonly UpdateBodiesDelegate UpdateBodies;
        public readonly SleepBodiesDelegate SleepBodies;
        public readonly Action<float> Cleanup;
        public readonly Action ClearForces;
        public readonly Func<SharedPhysicsSystem, float> GetInvDt0;
        public readonly Action<SharedPhysicsSystem, float> SetInvDt0;
        public readonly Func<SharedPhysicsSystem, bool> GetAutoClearForces;
        public readonly Func<SharedPhysicsSystem, bool> GetWarmStarting;
        public readonly Func<SharedPhysicsSystem, float> GetMaxLinearCorrection;
        public readonly Func<SharedPhysicsSystem, float> GetMaxAngularCorrection;
        public readonly Func<SharedPhysicsSystem, int> GetVelocityIterations;
        public readonly Func<SharedPhysicsSystem, int> GetPositionIterations;
        public readonly Func<SharedPhysicsSystem, float> GetMaxLinearVelocity;
        public readonly Func<SharedPhysicsSystem, float> GetMaxAngularVelocity;
        public readonly Func<SharedPhysicsSystem, float> GetMaxTranslationPerTick;
        public readonly Func<SharedPhysicsSystem, float> GetMaxRotationPerTick;
        public readonly Func<SharedPhysicsSystem, bool> GetSleepAllowed;
        public readonly Func<SharedPhysicsSystem, float> GetAngularToleranceSqr;
        public readonly Func<SharedPhysicsSystem, float> GetLinearToleranceSqr;
        public readonly Func<SharedPhysicsSystem, float> GetTimeToSleep;
        public readonly Func<SharedPhysicsSystem, float> GetVelocityThreshold;
        public readonly Func<SharedPhysicsSystem, float> GetBaumgarte;

        public SubProfileAccess(SharedPhysicsSystem physics, SharedBroadphaseSystem broadphase)
        {
            Physics = physics;
            Broadphase = broadphase;

            Islands = (List<SharedPhysicsSystem.IslandData>) RequireField(typeof(SharedPhysicsSystem), "_islands")
                .GetValue(physics)!;
            ActiveContacts = (LinkedList<Contact>) RequireField(typeof(SharedPhysicsSystem), "_activeContacts")
                .GetValue(physics)!;

            SolveJob = RequireField(typeof(SharedPhysicsSystem), "_solveIslandsJob").GetValue(physics)!;
            SolveJobInterface = (IParallelRobustJob) SolveJob;
            var jobType = SolveJob.GetType();
            SolveJobEnsureCapacity = (Action<int>) Delegate.CreateDelegate(
                typeof(Action<int>), SolveJob, RequireMethod(jobType, "EnsureCapacity"));
            SolveJobSetSystem = CompileFieldSetter<SharedPhysicsSystem>(jobType, "System");
            SolveJobSetData = CompileFieldSetter<SolverData>(jobType, "Data");
            SolveJobSetPrediction = CompileFieldSetter<bool>(jobType, "Prediction");
            GetSolvedPositions = CompileFieldGetter<Vector2[]>(jobType, "SolvedPositions");
            GetSolvedAngles = CompileFieldGetter<float[]>(jobType, "SolvedAngles");
            GetLinearVelocities = CompileFieldGetter<Vector2[]>(jobType, "LinearVelocities");
            GetAngularVelocities = CompileFieldGetter<float[]>(jobType, "AngularVelocities");
            GetSleepStatus = CompileFieldGetter<bool[]>(jobType, "SleepStatus");

            BuildIslands = (Action<bool>) Delegate.CreateDelegate(
                typeof(Action<bool>), physics, RequireMethod(typeof(SharedPhysicsSystem), "BuildIslands"));
            UpdateLerpData = (Action<List<Entity<PhysicsComponent, TransformComponent>>>) Delegate.CreateDelegate(
                typeof(Action<List<Entity<PhysicsComponent, TransformComponent>>>), physics,
                RequireMethod(typeof(SharedPhysicsSystem), "UpdateLerpData"));
            ReturnIsland = (IslandInDelegate) Delegate.CreateDelegate(
                typeof(IslandInDelegate), physics, RequireMethod(typeof(SharedPhysicsSystem), "ReturnIsland"));
            UpdateBodies = (UpdateBodiesDelegate) Delegate.CreateDelegate(
                typeof(UpdateBodiesDelegate), physics, RequireMethod(typeof(SharedPhysicsSystem), "UpdateBodies"));
            SleepBodies = (SleepBodiesDelegate) Delegate.CreateDelegate(
                typeof(SleepBodiesDelegate), physics, RequireMethod(typeof(SharedPhysicsSystem), "SleepBodies"));
            Cleanup = (Action<float>) Delegate.CreateDelegate(
                typeof(Action<float>), physics, RequireMethod(typeof(SharedPhysicsSystem), "Cleanup"));
            ClearForces = (Action) Delegate.CreateDelegate(
                typeof(Action), physics, RequireMethod(typeof(SharedPhysicsSystem), "ClearForces"));

            GetInvDt0 = CompileSystemFieldGetter<float>("_invDt0");
            SetInvDt0 = CompileSystemFieldSetter<float>("_invDt0");
            GetAutoClearForces = CompileSystemFieldGetter<bool>("_autoClearForces");
            GetWarmStarting = CompileSystemFieldGetter<bool>("_warmStarting");
            GetMaxLinearCorrection = CompileSystemFieldGetter<float>("_maxLinearCorrection");
            GetMaxAngularCorrection = CompileSystemFieldGetter<float>("_maxAngularCorrection");
            GetVelocityIterations = CompileSystemFieldGetter<int>("_velocityIterations");
            GetPositionIterations = CompileSystemFieldGetter<int>("_positionIterations");
            GetMaxLinearVelocity = CompileSystemFieldGetter<float>("_maxLinearVelocity");
            GetMaxAngularVelocity = CompileSystemFieldGetter<float>("_maxAngularVelocity");
            GetMaxTranslationPerTick = CompileSystemFieldGetter<float>("_maxTranslationPerTick");
            GetMaxRotationPerTick = CompileSystemFieldGetter<float>("_maxRotationPerTick");
            GetSleepAllowed = CompileSystemFieldGetter<bool>("_sleepAllowed");
            GetAngularToleranceSqr = CompileSystemFieldGetter<float>("AngularToleranceSqr");
            GetLinearToleranceSqr = CompileSystemFieldGetter<float>("LinearToleranceSqr");
            GetTimeToSleep = CompileSystemFieldGetter<float>("TimeToSleep");
            GetVelocityThreshold = CompileSystemFieldGetter<float>("_velocityThreshold");
            GetBaumgarte = CompileSystemFieldGetter<float>("_baumgarte");
        }
    }

    private sealed class BroadphaseSubProfileAccess
    {
        public readonly SharedBroadphaseSystem Broadphase;
        public readonly IEntityManager EntMan;
        public readonly SharedMapSystem MapSystem;
        public readonly HashSet<MapId> PrepareMapIds = new();
        public readonly object ContactJob;
        public readonly IParallelRobustJob ContactJobInterface;
        public readonly Action<HashSet<EntityUid>> FindGridContacts;
        public readonly Action<HashSet<EntityUid>> HandleGridCollisions;
        public readonly Action<object, float> SetContactJobFrameTime;
        public readonly Action ClearPairs;
        public readonly Func<object, int> GetPairsCount;
        public readonly ProcessPairsDelegate ProcessPairs;
        public readonly Func<object, float> GetBroadphaseFrameTime;
        public readonly List<FixtureProxy> JobMoveBuffer;
        public readonly object PairsList;
        public readonly EntityQuery<BroadphaseComponent> BroadphaseQuery;
        public readonly SharedTransformSystem Transform;
        public readonly Func<object, Dictionary<EntityUid, Matrix3x2>> GetBroadphaseWorldMatrices;
        public readonly Func<object, Dictionary<EntityUid, Matrix3x2>> GetBroadphaseInvWorldMatrices;

        public BroadphaseSubProfileAccess(SharedBroadphaseSystem broadphase, IEntityManager entMan)
        {
            Broadphase = broadphase;
            EntMan = entMan;
            MapSystem = entMan.System<SharedMapSystem>();
            ContactJob = RequireField(typeof(SharedBroadphaseSystem), "_contactJob").GetValue(broadphase)!;
            ContactJobInterface = (IParallelRobustJob) ContactJob;
            var jobType = ContactJob.GetType();

            FindGridContacts = (Action<HashSet<EntityUid>>) Delegate.CreateDelegate(
                typeof(Action<HashSet<EntityUid>>), broadphase,
                RequireMethod(typeof(SharedBroadphaseSystem), "FindGridContacts"));
            HandleGridCollisions = (Action<HashSet<EntityUid>>) Delegate.CreateDelegate(
                typeof(Action<HashSet<EntityUid>>), broadphase,
                RequireMethod(typeof(SharedBroadphaseSystem), "HandleGridCollisions"));
            SetContactJobFrameTime = CompileFieldSetter<float>(jobType, "FrameTime");
            GetBroadphaseFrameTime = CompileFieldGetter<float>(typeof(SharedBroadphaseSystem), "_frameTime");
            BroadphaseQuery = (EntityQuery<BroadphaseComponent>) RequireField(typeof(SharedBroadphaseSystem), "_broadphaseQuery")
                .GetValue(broadphase)!;
            Transform = (SharedTransformSystem) RequireField(typeof(SharedBroadphaseSystem), "_transform")
                .GetValue(broadphase)!;
            GetBroadphaseWorldMatrices = CompileFieldGetter<Dictionary<EntityUid, Matrix3x2>>(jobType, "BroadphaseWorldMatrices");
            GetBroadphaseInvWorldMatrices = CompileFieldGetter<Dictionary<EntityUid, Matrix3x2>>(jobType, "BroadphaseInvWorldMatrices");

            PairsList = RequireField(jobType, "Pairs").GetValue(ContactJob)!;
            var pairsType = PairsList.GetType();
            ClearPairs = (Action) Delegate.CreateDelegate(typeof(Action), PairsList, RequireMethod(pairsType, "Clear"));
            var countProp = pairsType.GetProperty("Count", BindingFlags.Instance | BindingFlags.Public)
                            ?? throw new InvalidOperationException($"{pairsType.FullName}.Count property not found");
            var pairsParam = Expression.Parameter(typeof(object), "pairs");
            GetPairsCount = Expression.Lambda<Func<object, int>>(
                Expression.Property(Expression.Convert(pairsParam, pairsType), countProp), pairsParam).Compile();
            ProcessPairs = BuildProcessPairsDelegate(pairsType);

            JobMoveBuffer = (List<FixtureProxy>) RequireField(jobType, "MoveBuffer").GetValue(ContactJob)!;

            var pairFlagType = typeof(SharedBroadphaseSystem).GetNestedType("PairFlag", BindingFlags.NonPublic | BindingFlags.Public)
                               ?? throw new InvalidOperationException("SharedBroadphaseSystem.PairFlag not found");
            var wakeBit = Convert.ToByte(Enum.Parse(pairFlagType, "Wake"));
            var gridBit = Convert.ToByte(Enum.Parse(pairFlagType, "Grid"));
            if (wakeBit != PairFlagWakeBit || gridBit != PairFlagGridBit)
                throw new InvalidOperationException(
                    $"Unexpected PairFlag bits: Wake={wakeBit}, Grid={gridBit}; expected {PairFlagWakeBit}, {PairFlagGridBit}");
        }

        private static ProcessPairsDelegate BuildProcessPairsDelegate(Type pairsListType)
        {
            var tupleType = pairsListType.GetGenericArguments()[0];
            var countProp = pairsListType.GetProperty("Count", BindingFlags.Instance | BindingFlags.Public)!;
            var indexer = pairsListType.GetProperty("Item", BindingFlags.Instance | BindingFlags.Public)!;
            var item1 = tupleType.GetField("Item1", BindingFlags.Instance | BindingFlags.Public)
                        ?? throw new InvalidOperationException("Pair tuple Item1 not found");
            var item2 = tupleType.GetField("Item2", BindingFlags.Instance | BindingFlags.Public)
                        ?? throw new InvalidOperationException("Pair tuple Item2 not found");
            var item3 = tupleType.GetField("Item3", BindingFlags.Instance | BindingFlags.Public)
                        ?? throw new InvalidOperationException("Pair tuple Item3 not found");
            var helper = typeof(PhysicsQuickBench).GetMethod(
                nameof(ProcessBroadphasePair), BindingFlags.Static | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException("ProcessBroadphasePair helper not found");

            var physics = Expression.Parameter(typeof(SharedPhysicsSystem), "physics");
            var pairs = Expression.Parameter(typeof(object), "pairs");
            var list = Expression.Variable(pairsListType, "list");
            var index = Expression.Variable(typeof(int), "index");
            var item = Expression.Variable(tupleType, "item");
            var breakLabel = Expression.Label();
            var body = Expression.Block(
                typeof(void),
                new[] { list, index, item },
                Expression.Assign(list, Expression.Convert(pairs, pairsListType)),
                Expression.Assign(index, Expression.Constant(0)),
                Expression.Loop(
                    Expression.IfThenElse(
                        Expression.LessThan(index, Expression.Property(list, countProp)),
                        Expression.Block(
                            Expression.Assign(item, Expression.Property(list, indexer, index)),
                            Expression.Call(
                                helper,
                                physics,
                                Expression.Field(item, item1),
                                Expression.Field(item, item2),
                                Expression.Convert(Expression.Field(item, item3), typeof(byte))),
                            Expression.PostIncrementAssign(index),
                            Expression.Empty()),
                        Expression.Break(breakLabel)),
                    breakLabel));
            return Expression.Lambda<ProcessPairsDelegate>(body, physics, pairs).Compile();
        }
    }

    private sealed class NativeCompareCounters
    {
        private readonly object _bp;
        private readonly object _solver;
        private readonly List<(string Name, Func<object, long> Get)> _bpLong = new();
        private readonly List<(string Name, Func<object, long> Get)> _solverLong = new();
        private readonly List<(string Name, Func<object, float> Get)> _solverFloat = new();
        private readonly Action<object> _resetBp;
        private readonly Action<object> _resetSolver;

        public NativeCompareCounters(SharedBroadphaseSystem broadphase, SharedPhysicsSystem physics)
        {
            _bp = RequireField(typeof(SharedBroadphaseSystem), "NativeBroadphase").GetValue(broadphase)
                  ?? throw new InvalidOperationException("SharedBroadphaseSystem.NativeBroadphase is null");
            _solver = physics;
            var bpType = _bp.GetType();
            var solverType = _solver.GetType();

            foreach (var name in new[]
                     {
                         "ShadowChecks", "ShadowMismatches", "Fallbacks", "Rebuilds", "SingleQueries", "BatchQueries",
                         "NativeBuilds", "CSharpBuilds", "NativeSingleQueries", "NativeBatchQueries",
                         "CSharpSingleQueries", "CSharpBatchQueries", "DeferredRebuilds",
                         "NativeContactQueries", "CSharpContactQueries",
                     })
            {
                _bpLong.Add((name, CompileNumericGetter<long>(bpType, name)));
            }

            foreach (var name in new[]
                     {
                         "ShadowChecks", "ShadowMismatches", "Fallbacks", "SolvedIslands", "NativeIslands", "CSharpIslands",
                     })
            {
                _solverLong.Add((name, CompileNumericGetter<long>(solverType, name)));
            }

            foreach (var name in new[] { "MaxPosDiff", "MaxAngleDiff", "MaxVelDiff", "MaxImpulseDiff" })
            {
                _solverFloat.Add((name, CompileNumericGetter<float>(solverType, name)));
            }

            _resetBp = CompileParameterlessAction(bpType, "ResetCounters");
            _resetSolver = CompileParameterlessAction(solverType, "ResetNativeCounters");
        }

        private static Func<object, T> CompileNumericGetter<T>(Type type, string name)
        {
            var prop = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                       ?? throw new InvalidOperationException($"{type.FullName}.{name} property not found");
            var obj = Expression.Parameter(typeof(object), "obj");
            var access = Expression.Property(Expression.Convert(obj, type), prop);
            return Expression.Lambda<Func<object, T>>(Expression.Convert(access, typeof(T)), obj).Compile();
        }

        private static Action<object> CompileParameterlessAction(Type type, string name)
        {
            var method = type.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, Type.EmptyTypes, null)
                         ?? throw new InvalidOperationException($"{type.FullName}.{name} method not found");
            var obj = Expression.Parameter(typeof(object), "obj");
            return Expression.Lambda<Action<object>>(Expression.Call(Expression.Convert(obj, type), method), obj).Compile();
        }

        public void Reset()
        {
            _resetBp(_bp);
            _resetSolver(_solver);
        }

        public long GetBpLong(string name)
        {
            foreach (var item in _bpLong)
            {
                if (item.Name == name)
                    return item.Get(_bp);
            }
            throw new InvalidOperationException($"Unknown broadphase counter {name}");
        }

        public long GetSolverLong(string name)
        {
            foreach (var item in _solverLong)
            {
                if (item.Name == name)
                    return item.Get(_solver);
            }
            throw new InvalidOperationException($"Unknown solver counter {name}");
        }

        public void Print(string tag)
        {
            Console.WriteLine($"  Native counters [{tag}]:");
            Console.WriteLine("    Broadphase: " + string.Join(", ", _bpLong.Select(c => $"{c.Name}={c.Get(_bp)}")));
            Console.WriteLine("    Solver: " +
                              string.Join(", ", _solverLong.Select(c => $"{c.Name}={c.Get(_solver)}")) + ", " +
                              string.Join(", ", _solverFloat.Select(c => $"{c.Name}={c.Get(_solver):E3}")));
        }

        public void AssertBackend(string tag, int broadphase, int solver, bool lookupOnly = false)
        {
            var nativeQueries = GetBpLong(lookupOnly ? "NativeSingleQueries" : "NativeContactQueries");
            var csharpQueries = GetBpLong(lookupOnly ? "CSharpSingleQueries" : "CSharpContactQueries");
            var nativeIslands = GetSolverLong("NativeIslands");
            var csharpIslands = GetSolverLong("CSharpIslands");
            if (GetBpLong("Fallbacks") != 0 || GetSolverLong("Fallbacks") != 0)
                throw new InvalidOperationException($"[{tag}] unexpected fallback during measurement");
            if ((broadphase is 1 or 2) != (nativeQueries > 0) || (broadphase == 3) != (csharpQueries > 0))
                throw new InvalidOperationException(
                    $"[{tag}] unexpected broadphase activity for mode {broadphase}: native={nativeQueries}, C# flat={csharpQueries}");
            if ((solver is 1 or 2) != (nativeIslands > 0) || (solver == 3) != (csharpIslands > 0))
                throw new InvalidOperationException(
                    $"[{tag}] unexpected solver activity for mode {solver}: native={nativeIslands}, C# SoA={csharpIslands}");

            if (broadphase == 1 && (GetBpLong("ShadowChecks") == 0 || GetBpLong("ShadowMismatches") != 0))
                throw new InvalidOperationException($"[{tag}] missing or failed broadphase shadow checks");
            if (solver == 1 && (GetSolverLong("ShadowChecks") == 0 || GetSolverLong("ShadowMismatches") != 0))
                throw new InvalidOperationException($"[{tag}] missing or failed solver shadow checks");
        }
    }

    private static void ProcessBroadphasePair(
        SharedPhysicsSystem physics,
        FixtureProxy proxyA,
        FixtureProxy proxyB,
        byte rawFlags)
    {
        var otherBody = proxyB.Body;
        var contactFlags = ContactFlags.None;

        if ((rawFlags & PairFlagWakeBit) == PairFlagWakeBit)
        {
            physics.WakeBody(proxyA.Entity, force: true, body: proxyA.Body);
            physics.WakeBody(proxyB.Entity, force: true, body: otherBody);
        }

        if ((rawFlags & PairFlagGridBit) == PairFlagGridBit)
            contactFlags |= ContactFlags.Grid;

        physics.AddPair(proxyA.FixtureId, proxyB.FixtureId, proxyA, proxyB, flags: contactFlags);
    }

    private sealed class IslandStatsSnapshot
    {
        public int IslandCount;
        public int TotalBodies;
        public int TotalContacts;
        public int TotalJoints;
        public int LoneIslands;
        public int SolvedIslands;
        public double BodyMin;
        public double BodyAvg;
        public double BodyP50;
        public double BodyP95;
        public double BodyMax;
        public double ContactMin;
        public double ContactAvg;
        public double ContactP50;
        public double ContactP95;
        public double ContactMax;
        public int Bucket1;
        public int Bucket2To4;
        public int Bucket5To8;
        public int Bucket9To16;
        public int Bucket17To32;
        public int Bucket33Plus;
        public TopIslandEntry[] Top = Array.Empty<TopIslandEntry>();
    }

    private readonly record struct TopIslandEntry(
        int Rank,
        int Index,
        int Bodies,
        int Contacts,
        int Joints,
        bool Lone,
        bool Solved,
        int Offset);

    private readonly record struct PhysicsEntityEntry(
        EntityUid Uid,
        PhysicsComponent Body,
        TransformComponent Xform);

    private sealed class BodyStateSnapshot
    {
        public Vector2[] LocalPositions = Array.Empty<Vector2>();
        public double[] LocalRotations = Array.Empty<double>();
        public Vector2[] LinearVelocities = Array.Empty<Vector2>();
        public float[] AngularVelocities = Array.Empty<float>();
        public bool[] Awake = Array.Empty<bool>();
        public float[] SleepTimes = Array.Empty<float>();
        public Vector2[] Forces = Array.Empty<Vector2>();
        public float[] Torques = Array.Empty<float>();
        public bool[] CanCollide = Array.Empty<bool>();
        public bool[] Island = Array.Empty<bool>();
        public List<Entity<PhysicsComponent, TransformComponent>> AwakeBodiesOrder = new();
        public float InvDt0;
    }

    private sealed class ContactStateSnapshot
    {
        public Contact[] Contacts = Array.Empty<Contact>();
        public Manifold[] Manifolds = Array.Empty<Manifold>();
        public ContactFlags[] Flags = Array.Empty<ContactFlags>();
        public bool[] Enabled = Array.Empty<bool>();
        public bool[] IsTouching = Array.Empty<bool>();
    }

    private sealed class SubProfileConfigResult
    {
        public int Threads;
        public SubPhaseStats[] Phases = Array.Empty<SubPhaseStats>();
        public SubPhaseStats Total = default!;
        public int Substeps;
        public double PairsPerSubstep;
        public double PairsPerTick;
    }

    private sealed class PhysicsSubProfiler
    {
        private readonly IEntityManager _entMan;
        private readonly IConfigurationManager _cfg;
        private readonly IGameTiming _timing;
        private readonly IParallelManager _parallel;
        private readonly PhysicsHarness _harness;
        private readonly SharedTransformSystem _xformSys;
        private readonly SharedPhysicsSystem _physics;
        private readonly SharedBroadphaseSystem _broadphase;
        private readonly List<BodyEntry> _trackedBodies;
        private readonly MapCoordinates[] _edibleCoords;
        private readonly int _warmupTicks;
        private readonly int _measureTicks;
        private readonly SubProfileAccess _solve;
        private readonly BroadphaseSubProfileAccess _bp;
        private readonly Action<PhysicsComponent, Vector2> _setLinearVelocity;
        private readonly Action<PhysicsComponent, float> _setAngularVelocity;
        private readonly Action<PhysicsComponent, bool> _setAwake;
        private readonly Action<PhysicsComponent, float> _setSleepTime;
        private readonly Action<PhysicsComponent, Vector2> _setForce;
        private readonly Action<PhysicsComponent, float> _setTorque;
        private readonly Action<PhysicsComponent, bool> _setCanCollide;
        private readonly Action<PhysicsComponent, bool> _setIsland;
        private readonly Func<PhysicsComponent, Dictionary<int, int>> _getIslandIndex;
        private IslandStatsSnapshot? _islandStats;

        public PhysicsSubProfiler(
            IEntityManager entMan,
            IConfigurationManager cfg,
            IGameTiming timing,
            IParallelManager parallel,
            PhysicsHarness harness,
            SharedTransformSystem xformSys,
            List<BodyEntry> trackedBodies,
            MapCoordinates[] edibleCoords,
            int warmupTicks,
            int measureTicks)
        {
            _entMan = entMan;
            _cfg = cfg;
            _timing = timing;
            _parallel = parallel;
            _harness = harness;
            _xformSys = xformSys;
            _physics = harness.PhysicsSys;
            _broadphase = entMan.System<SharedBroadphaseSystem>();
            _trackedBodies = trackedBodies;
            _edibleCoords = edibleCoords;
            _warmupTicks = warmupTicks;
            _measureTicks = measureTicks;
            _solve = new SubProfileAccess(_physics, _broadphase);
            _bp = new BroadphaseSubProfileAccess(_broadphase, _entMan);
            _setLinearVelocity = CompilePhysicsFieldSetter<Vector2>(nameof(PhysicsComponent.LinearVelocity));
            _setAngularVelocity = CompilePhysicsFieldSetter<float>(nameof(PhysicsComponent.AngularVelocity));
            _setAwake = CompilePhysicsFieldSetter<bool>(nameof(PhysicsComponent.Awake));
            _setSleepTime = CompilePhysicsFieldSetter<float>(nameof(PhysicsComponent.SleepTime));
            _setForce = CompilePhysicsFieldSetter<Vector2>(nameof(PhysicsComponent.Force));
            _setTorque = CompilePhysicsFieldSetter<float>(nameof(PhysicsComponent.Torque));
            _setCanCollide = CompilePhysicsFieldSetter<bool>(nameof(PhysicsComponent.CanCollide));
            _setIsland = CompilePhysicsFieldSetter<bool>(nameof(PhysicsComponent.Island));
            _getIslandIndex = CompilePhysicsFieldGetter<Dictionary<int, int>>(nameof(PhysicsComponent.IslandIndex));
        }

        public void RunNativeCompare(EntityUid[] untypedAnchors, MapCoordinates[] factionCoords, IRobustRandom rng)
        {
            var libPath = Environment.GetEnvironmentVariable("PHYSICS_CORE_LIB");
            if (!string.IsNullOrWhiteSpace(libPath))
                _cfg.SetCVar(PhysicsNativeCVars.NativeLib, libPath);

            var counters = new NativeCompareCounters(_broadphase, _physics);
            Console.WriteLine(new string('=', 118));
            Console.WriteLine($"=== PHYSICS_COMPARE=1 native physics-core compare | warmup={_warmupTicks}, iters={_measureTicks} ===");
            Console.WriteLine($"library env PHYSICS_CORE_LIB='{libPath ?? string.Empty}', configured physics.native_lib='{_cfg.GetCVar(PhysicsNativeCVars.NativeLib)}'");
            Console.WriteLine();

            RunIslands(counters, rng);

            Console.WriteLine(new string('=', 118));
            Console.WriteLine("PHYSICS_COMPARE=1 complete. Requested backends exercised, no fallbacks or shadow mismatches.");
            Console.WriteLine();
        }

        private static string ModeDescription(int mode) => mode switch
        {
            0 => "C# B2DynamicTree baseline",
            1 => "shadow parity check",
            2 => "Blood native",
            3 => "C# flat BVH / SoA control",
            _ => $"mode {mode}",
        };

        private static readonly ConfigSpec Config45Hz = new(3, "45 Hz (1 substep), threads=6", 45, 6, 1f / 45f, 1);

        [StructLayout(LayoutKind.Sequential)]
        private struct CpuTime
        {
            public long Sec;
            public long Nano;
        }

        [DllImport("libc", EntryPoint = "clock_gettime")]
        private static extern int ReadCpuTime(int clock, out CpuTime value);
        private static long CpuNanos(int clock)
        {
            if (ReadCpuTime(clock, out var t) != 0)
                throw new InvalidOperationException("clock_gettime failed");
            return t.Sec * 1_000_000_000L + t.Nano;
        }
        private long _lastCpu, _lastMain, _lastAlloc;
        private double[] _latestWall = Array.Empty<double>();

        private void ValidateTreeMutations()
        {
            PirateFrame.Verify=true;
            PirateFrame.Probes=PirateFrame.Hits=0;
            PirateFrame.Every=1;
            var rng=new Random(DefaultSeed);
            foreach (var ext in new[]{0f,1f/32})
            {
                var tree=new B2DynamicTree<EntityUid>(ext);
                var handles=new DynamicTree.Proxy[256];
                var original=Box2.CenteredAround(Vector2.Zero,new Vector2(0f));
                var shifted=new Box2(-0f,+0f,0f,+0f);
                for(var i=0;i<handles.Length;i++)
                    handles[i]=tree.CreateProxy((i&1)==0?original:shifted,(uint)(1+(i%31)),new EntityUid(i+1));
                for(var j=0;j<8;j++)
                for(var i=0;i<handles.Length;i++)
                {
                    var p=new Vector2(1+j,-2-j);
                    tree.MoveProxy(handles[i],new Box2(p,p));
                }
                for(var t=0;t<1500;t++)
                {
                    var i=rng.Next(handles.Length);
                    var p=new Vector2(rng.NextSingle()*80-40,rng.NextSingle()*80-40);
                    if(t%17==0) p=Vector2.Zero;
                    var box=new Box2(p,p+new Vector2((t%15)/10f,(t%7)/10f));
                    if(t%13==0)
                    {
                        tree.DestroyProxy(handles[i]);
                        handles[i]=tree.CreateProxy(box,(uint)(1+(t%19)),new EntityUid(t+1));
                    }
                    else tree.MoveProxy(handles[i],box);
                    if (t==600) tree.ShiftOrigin(new Vector2(.5f,-.5f));
                    if(t==700 || t==1100) tree.Rebuild(true);
                    if(t==850) tree.EnlargeProxy(handles[9],new Box2(-150,-150,160,160));
                    if(t==851) tree.EnlargeProxy(handles[14],new Box2(-330,120,-290,170));
                }
                foreach(var h in handles) tree.DestroyProxy(h);
            }
            var rotation=0;
            foreach(var capacity in new[]{16,17,32,33,64,65,256,257})
            {
                foreach(var kind in new[]{"zeros","nan","infinity","rotate","loose","shift"})
                {
                    var t=new B2DynamicTree<EntityUid>(0f,capacity);
                    var leaves=new List<DynamicTree.Proxy>();
                    for(var i=0;i<capacity+1;i++)
                    {
                        var x=(i%3)==0 ? -0f : (i%3)==1 ? +0f : i/7f;
                        var y=(i%5)==0 ? -0f : (i%5)==1 ? +0f : -i/5f;
                        var box=new Box2(x,y,x,y);
                        leaves.Add(t.CreateProxy(box,1u<<(i&31),new EntityUid(i+1)));
                    }
                    switch(kind)
                    {
                        case "nan":
                            t.MoveProxy(leaves[^1],new Box2(float.NaN,1f,3f,2f));
                            t.MoveProxy(leaves[0],new Box2(-3f,float.NaN,2f,0f));
                            break;
                        case "infinity":
                            t.MoveProxy(leaves[^1],new Box2(float.NegativeInfinity,-1f,3f,2f));
                            break;
                        case "rotate":
                            if(t.PirateRotateBelowRoot()) rotation++;
                            break;
                        case "loose":
                            t.EnlargeProxy(leaves[0],new Box2(420,30,422,34));
                            t.EnlargeProxy(leaves[^1],new Box2(-900,-10,-890,20));
                            break;
                        case "shift":
                            t.ShiftOrigin(new Vector2(-1.125f,11.3125f));
                            break;
                    }
                    for(var i=0;i<leaves.Count;i++)
                    {
                        var pt=new Vector2((i%3==0?-1f:1f)*i,i%2==0?-0f:0f);
                        t.MoveProxy(leaves[i],new Box2(pt,pt));
                    }
                    for(var i=leaves.Count-1;i>=0;i--)
                        t.DestroyProxy(leaves[i]);
                }
            }
            if(rotation!=8 || PirateFrame.Probes!=PirateFrame.Hits)
                throw new Exception("Incomplete edge coverage");
            Console.WriteLine($"TREE_EDGES rotate={rotation} nan=8 infinity=8 zero=8 loose=8 shift=8 capacities=8");
            Console.WriteLine($"GRID_EDGE probes={PirateFrame.Probes} hits={PirateFrame.Hits}");
            PirateFrame.Verify=false;
        }

        private void RunIslands(NativeCompareCounters counters, IRobustRandom rng)
        {
            if (Stopwatch.Frequency != 1_000_000_000L)
                throw new InvalidOperationException("Linux nanosecond stopwatch expected");
            PirateFrame.Clock=()=>CpuNanos(3);
            var expiry=_entMan.System<Robust.Server.Spawners.TimedDespawnSystem>();
            var loads=_entMan.System<Content.Server.Electrocution.ElectrocutionSystem>();
            var history=_entMan.System<Content.Server.Movement.Systems.LagCompensationSystem>();
            var processDeletes=typeof(EntityManager).GetMethod("ProcessQueueudDeletions", BindingFlags.Instance | BindingFlags.NonPublic)!.CreateDelegate<Action>(_entMan);
            var target=_trackedBodies[0].InitialCoords.EntityId;
            var bp=_entMan.GetComponent<BroadphaseComponent>(target);
            if(!_timing.IsFirstTimePredicted) throw new InvalidOperationException("Expiry disabled");
            void Cleanup(float dt)
            {
                history.Update(dt);
                loads.Update(dt);
                expiry.Update(dt);
                processDeletes();
                _entMan.CullRemovedComponents();
            }
            ValidateTreeMutations();
            PirateFrame.Every=101;
            const int rounds=20;
            const int words=13;
            var dense=Environment.GetEnvironmentVariable("DENSE")=="1" ? 1 : 0;
            var record = new int[3*rounds*_measureTicks*words];
            var cursor=0;
            foreach (var hz in new[]{45,30,20})
            {
                ConfigureThreads(6,hz);
                ValidateConfig(6,1,hz);
                Console.WriteLine($"GRID_CONFIG dense={dense} frames={_measureTicks} warm={_warmupTicks} hz={hz} min={TargetMinTickrate} substeps={_harness.GetSubsteps()} cores={Environment.ProcessorCount} workers={_parallel.ParallelProcessCount}");
                for (var round=-2;round<rounds;round++)
                {
                    var backend = round == -2 ? 1 : 2;
                    _cfg.SetCVar(PhysicsNativeCVars.BroadphaseNative,backend);
                    _cfg.SetCVar(PhysicsNativeCVars.SolverNative,backend);
                    rng.SetSeed(DefaultSeed);
                    PirateFrame.Probes=PirateFrame.Hits=0;
                    PirateFrame.Verify=round<0;
                    ResetScene(_trackedBodies, _xformSys, _physics);
                    for (var t=-_warmupTicks;t<_measureTicks;t++)
                    {
                        if (t==0) counters.Reset();
                        _timing.CurTick = new GameTick(_timing.CurTick.Value+1);
                        PrepareTick(_trackedBodies, _physics, _xformSys,t+_warmupTicks);
                        var id=(t^(t>>1)^round^(round>>1))&1;
                        PirateFrame.Candidate=id==1;
                        PirateFrame.ApplyMain=PirateFrame.ApplyWall=0;
                        var gc=GC.CollectionCount(0);
                        var allocated=GC.GetAllocatedBytesForCurrentThread();
                        var process=CpuNanos(2);
                        var main=CpuNanos(3);
                        var wall=Stopwatch.GetTimestamp();
                        _harness.ControlUpdate(1f/hz);
                        wall=Stopwatch.GetTimestamp()-wall;
                        main=CpuNanos(3)-main;
                        process=CpuNanos(2)-process;
                        var gcDelta=GC.CollectionCount(0)-gc;
                        var allocDelta=GC.GetAllocatedBytesForCurrentThread()-allocated;
                        Cleanup(1f/hz);
                        if(t<0 || round<0) continue;
                        record[cursor++]=hz;
                        record[cursor++]=round;
                        record[cursor++]=t;
                        record[cursor++]=id;
                        record[cursor++]=(int)PirateFrame.ApplyMain;
                        record[cursor++]=(int)PirateFrame.ApplyWall;
                        record[cursor++]=(int)main;
                        record[cursor++]=(int)process;
                        record[cursor++]=(int)wall;
                        record[cursor++]=gcDelta;
                        record[cursor++]=(int)allocDelta;
                        record[cursor++]=_physics.AwakeBodies.Count;
                        record[cursor++]=_harness.GetContactCount();
                    }
                    counters.AssertBackend("tree comparison",backend,backend);
                    if(round<0 && (PirateFrame.Probes<=0 || PirateFrame.Hits<=0))
                        throw new InvalidOperationException("Missing real tree parity");
                    Console.WriteLine($"TREE_HEIGHT dense={dense} hz={hz} round={round} uid={target} audio={_entMan.Count<Robust.Shared.Audio.Components.AudioComponent>()} loads={_entMan.Count<Content.Server.Electrocution.ElectrocutionComponent>()} {bp.DynamicTree.Tree.PiratePath("dynamic")} {bp.SundriesTree._b2Tree.PiratePath("other")} {bp.StaticTree.Tree.PiratePath("static")} {bp.StaticSundriesTree._b2Tree.PiratePath("fixed")}");
                    Console.WriteLine($"GRID_BLOCK dense={dense} hz={hz} round={round} checks={PirateFrame.Probes} hits={PirateFrame.Hits} queries={counters.GetBpLong("NativeContactQueries")} islands={counters.GetSolverLong("NativeIslands")}");
                }
            }
            if(cursor!=record.Length)
                throw new InvalidOperationException("Missing samples");
            using(var output=File.Create(Path.Combine(Environment.GetEnvironmentVariable("RECORD_DIR")!,$"grid-{dense}.bin")))
                output.Write(MemoryMarshal.AsBytes(record.AsSpan()));
            Console.WriteLine($"GRID_RECORDED dense={dense} frames={cursor/words}");
        }

        private ConfigResult MeasureNativePhases(
            ConfigSpec spec,
            (int Broadphase, int Solver) mode,
            NativeCompareCounters counters)
        {
            _cfg.SetCVar(PhysicsNativeCVars.BroadphaseNative, mode.Broadphase);
            _cfg.SetCVar(PhysicsNativeCVars.SolverNative, mode.Solver);
            ResetScene(_trackedBodies, _xformSys, _physics);

            for (var w = 0; w < _warmupTicks; w++)
            {
                _timing.CurTick = new GameTick(_timing.CurTick.Value + 1);
                PrepareTick(_trackedBodies, _physics, _xformSys, w);
                _harness.ControlUpdate(spec.Dt);
            }

            counters.Reset();
            var phaseSamples = new double[6][];
            for (var p = 0; p < 6; p++)
                phaseSamples[p] = new double[_measureTicks];
            var allocTotals = new long[6];
            var awakeSamples = new int[_measureTicks];
            var contactSamples = new int[_measureTicks];
            var moveBufferSum = 0.0;

            _latestWall = new double[_measureTicks];
            var allocStart = GC.GetTotalAllocatedBytes(true);
            var mainStart = CpuNanos(3);
            var cpuStart = CpuNanos(2);
            for (var t = 0; t < _measureTicks; t++)
            {
                _timing.CurTick = new GameTick(_timing.CurTick.Value + 1);
                PrepareTick(_trackedBodies, _physics, _xformSys, _warmupTicks + t);
                var wallStart = Stopwatch.GetTimestamp();
                _harness.ControlUpdate(spec.Dt);
                _latestWall[t] = TicksToUs(Stopwatch.GetTimestamp() - wallStart);
                awakeSamples[t] = _physics.AwakeBodies.Count;
                contactSamples[t] = _harness.GetContactCount();
            }

            _lastCpu = CpuNanos(2) - cpuStart;
            _lastMain = CpuNanos(3) - mainStart;
            _lastAlloc = GC.GetTotalAllocatedBytes(true)-allocStart;
            var phaseStats = new BenchStats[6];
            for (var p = 0; p < 6; p++)
                phaseStats[p] = new BenchStats(PhaseNames[p], phaseSamples[p], allocTotals[p]);

            double awakeAvg = 0, contactAvg = 0;
            int awakeMin = int.MaxValue, awakeMax = 0;
            int contactMin = int.MaxValue, contactMax = 0;
            for (var t = 0; t < _measureTicks; t++)
            {
                awakeAvg += awakeSamples[t];
                contactAvg += contactSamples[t];
                awakeMin = Math.Min(awakeMin, awakeSamples[t]);
                awakeMax = Math.Max(awakeMax, awakeSamples[t]);
                contactMin = Math.Min(contactMin, contactSamples[t]);
                contactMax = Math.Max(contactMax, contactSamples[t]);
            }
            awakeAvg = _measureTicks > 0 ? awakeAvg / _measureTicks : 0;
            contactAvg = _measureTicks > 0 ? contactAvg / _measureTicks : 0;

            return new ConfigResult
            {
                Spec = spec,
                PhaseStats = phaseStats,
                AwakeMin = awakeMin,
                AwakeAvg = awakeAvg,
                AwakeMax = awakeMax,
                ContactMin = contactMin,
                ContactAvg = contactAvg,
                ContactMax = contactMax,
                MoveBufferPerSubstep = moveBufferSum / Math.Max(1, _measureTicks * spec.ExpectedSubsteps),
            };
        }

        private void RunNativeFullTickCompare(NativeCompareCounters counters)
        {
            var specs = new[]
            {
                new ConfigSpec(1, "20 Hz (2 substeps), threads=6", 20, 6, 1f / 20f, 2),
                new ConfigSpec(2, "30 Hz (1 substep), threads=6", 30, 6, 1f / 30f, 1),
                Config45Hz,
            };
            var modes = new (int Broadphase, int Solver)[] { (0, 0), (3, 3), (2, 2), (2, 0), (1, 1) };

            foreach (var spec in specs)
            {
                ConfigureThreads(spec.Threads, spec.TickRate);
                ValidateConfig(spec.Threads, spec.ExpectedSubsteps, spec.TickRate);

                Console.WriteLine(new string('=', 118));
                Console.WriteLine($"Physics phase comparison | {spec.Label} | dt={spec.Dt:F4}s, NetTickrate={_timing.TickRate}, TargetMinimumTickrate={TargetMinTickrate}, substeps={_harness.GetSubsteps()}, ParallelProcessCount={_parallel.ParallelProcessCount}");
                Console.WriteLine($"warmup={_warmupTicks} ticks, measure={_measureTicks} ticks; phase samples per tick (summed over {spec.ExpectedSubsteps} substep(s)), us; alloc B/t current thread.");
                Console.WriteLine();

                var phaseMeans = new Dictionary<(int, int), double[]>();
                foreach (var mode in modes)
                {
                    var run = MeasureNativePhases(spec, mode, counters);
                    var phaseStats = run.PhaseStats;
                    var means = new double[6];
                    for (var p = 0; p < 6; p++)
                        means[p] = phaseStats[p].Mean;
                    phaseMeans[mode] = means;

                    var tag = $"{spec.Label}, broadphase/solver={mode.Broadphase}/{mode.Solver}";
                    Console.WriteLine($"--- {tag} ---");
                    Console.WriteLine($"Scene during measure: AwakeBodies min/avg/max={run.AwakeMin}/{run.AwakeAvg:F1}/{run.AwakeMax}, ActiveContacts min/avg/max={run.ContactMin}/{run.ContactAvg:F1}/{run.ContactMax}, MoveBuffer avg/substep={run.MoveBufferPerSubstep:F1}");
                    PrintStatsHeader();
                    var totalMean = phaseStats[5].Mean;
                    for (var p = 0; p < 5; p++)
                        PrintStatsRow(phaseStats[p], totalMean);
                    PrintStatsRow(phaseStats[5], totalMean);
                    counters.Print(tag);
                    counters.AssertBackend(tag, mode.Broadphase, mode.Solver);
                    Console.WriteLine();
                }

                Console.WriteLine($"=== Physics phases — {spec.Label} (mean us and speedup vs 0/0) ===");
                Console.Write($"{"Phase",-22}");
                foreach (var mode in modes)
                {
                    var label = $"{mode.Broadphase}/{mode.Solver}";
                    Console.Write($" | {label,17}");
                }
                Console.WriteLine();
                for (var p = 0; p < 6; p++)
                {
                    Console.Write($"{PhaseNames[p],-22}");
                    foreach (var mode in modes)
                    {
                        var mean = phaseMeans[mode][p];
                        var speedup = mean > 0 ? phaseMeans[(0, 0)][p] / mean : 0.0;
                        Console.Write($" | {mean,9:F1} {speedup,6:F2}x");
                    }
                    Console.WriteLine();
                }
                Console.WriteLine();
            }
        }

        // Repeat after the original scenarios so they keep their original scene history.
        // Each backend runs first, second and last once, with the same tracked bodies and inputs.
        private void RunWarm45Compare(NativeCompareCounters counters, IRobustRandom rng)
        {
            var modes = new (int Broadphase, int Solver)[] { (0, 0), (2, 0), (2, 2) };
            var runs = modes.Select(_ => new ConfigResult[modes.Length]).ToArray();
            ConfigureThreads(Config45Hz.Threads, Config45Hz.TickRate);
            ValidateConfig(Config45Hz.Threads, Config45Hz.ExpectedSubsteps, Config45Hz.TickRate);
            Console.WriteLine($"=== Warm physics repeats | {Config45Hz.Label} | warmup={_warmupTicks}, iters={_measureTicks}, seed={DefaultSeed} ===");
            for (var round = 0; round < modes.Length; round++)
            {
                for (var slot = 0; slot < modes.Length; slot++)
                {
                    var index = (round + slot) % modes.Length;
                    var mode = modes[index];
                    rng.SetSeed(DefaultSeed);
                    var run = MeasureNativePhases(Config45Hz, mode, counters);
                    runs[index][round] = run;
                    var total = run.PhaseStats[^1];
                    var tag = $"45 Hz round={round + 1}, slot={slot + 1}, broadphase/solver={mode.Broadphase}/{mode.Solver}";
                    Console.WriteLine($"{tag} | total mean/p50/p95/p99 us={total.Mean:F1}/{total.P50:F1}/{total.P95:F1}/{total.P99:F1}" +
                        $" | awake={run.AwakeAvg:F1}, contacts={run.ContactAvg:F1}, moveBuffer={run.MoveBufferPerSubstep:F1}" +
                        $" | nativeQueries={counters.GetBpLong("NativeContactQueries")}, nativeIslands={counters.GetSolverLong("NativeIslands")}" +
                        $" | fallbacks bp/solver={counters.GetBpLong("Fallbacks")}/{counters.GetSolverLong("Fallbacks")}");
                    counters.AssertBackend(tag, mode.Broadphase, mode.Solver);
                }
            }

            static double Median(IEnumerable<double> values) => Percentile(values.OrderBy(v => v).ToArray(), 0.5);

            // ResetScene rewinds the tracked bodies, but the surrounding station keeps simulating.
            // Keep the raw samples visible and suppress ratios if any paired run did different work.
            static bool Close(double reference, double value) => reference > 0 && Math.Abs(value - reference) <= reference * 0.03;

            static string PairedSpeedup(ConfigResult[] baseline, ConfigResult[] candidate)
            {
                var ratios = new double[baseline.Length];
                for (var i = 0; i < baseline.Length; i++)
                {
                    var a = baseline[i];
                    var b = candidate[i];
                    if (!Close(a.AwakeAvg, b.AwakeAvg) || !Close(a.ContactAvg, b.ContactAvg) ||
                        !Close(a.MoveBufferPerSubstep, b.MoveBufferPerSubstep) || b.PhaseStats[^1].Mean <= 0)
                        return "N/A";
                    ratios[i] = a.PhaseStats[^1].Mean / b.PhaseStats[^1].Mean;
                }
                return $"{Median(ratios):F3}x";
            }

            Console.WriteLine("45 Hz totals | median paired speedup by round (N/A for >3% work drift), percentiles pooled across measured ticks");
            for (var i = 0; i < modes.Length; i++)
            {
                var group = runs[i];
                var total = new BenchStats("Total", group.SelectMany(r => r.PhaseStats[^1].Samples).ToArray(),
                    group.Sum(r => r.PhaseStats[^1].TotalAlloc));
                var solverSpeedup = i == 2 ? $", vs 2/0={PairedSpeedup(runs[1], group)}" : string.Empty;
                Console.WriteLine($"  {modes[i].Broadphase}/{modes[i].Solver} | median of means us (bp/solve/total)=" +
                    $"{Median(group.Select(r => r.PhaseStats[1].Mean)):F1}/{Median(group.Select(r => r.PhaseStats[3].Mean)):F1}/{Median(group.Select(r => r.PhaseStats[^1].Mean)):F1}" +
                    $" | total p50/p95/p99 us={total.P50:F1}/{total.P95:F1}/{total.P99:F1}, current-thread B/t={total.AllocPerTick:F0}" +
                    $" | vs 0/0={PairedSpeedup(runs[0], group)}{solverSpeedup}");
            }
            Console.WriteLine();
        }

        private void RunNativeScenarioBCompare(
            EntityUid[] untypedAnchors,
            MapCoordinates[] factionCoords,
            NativeCompareCounters counters)
        {
            var lookup = _entMan.System<EntityLookupSystem>();
            var untypedSet = new HashSet<EntityUid>();
            var factionSet = new HashSet<Entity<NpcFactionMemberComponent>>();
            var edibleSet = new HashSet<Entity<IComponent>>();
            var queryLabels = new[]
            {
                $"Untyped 0.6m Dynamic|Static|Approx ({UntypedQueriesPerTick}q/t)",
                $"Typed NpcFactionMember 8m Uncontained ({FactionQueriesPerTick}q/t)",
                $"Typed Type Edible 8m All ({EdibleQueriesPerTick}q/t)",
                "Combined (100q/t)",
            };
            var modes = new[] { 0, 3, 2, 1 };
            const int scenarioBWarmupTicks = 10;
            long[][]? baselineHits = null;
            var queryStatsByMode = new Dictionary<int, BenchStats[]>();

            ResetScene(_trackedBodies, _xformSys, _physics);
            Console.WriteLine(new string('=', 118));
            Console.WriteLine($"Scenario B — EntityLookup spatial queries compare | warmup={scenarioBWarmupTicks}, iters={_measureTicks}, 100 queries/tick");
            Console.WriteLine();

            foreach (var mode in modes)
            {
                _cfg.SetCVar(PhysicsNativeCVars.BroadphaseNative, mode);
                _cfg.SetCVar(PhysicsNativeCVars.SolverNative, 0);

                var categorySamples = new double[4][];
                for (var c = 0; c < categorySamples.Length; c++)
                    categorySamples[c] = new double[_measureTicks];
                var categoryAllocs = new long[4];
                var categoryHits = new long[4];
                var categoryQueryCounts = new long[4];

                void RunQueryBatch(double[][]? samples, long[]? allocs, int sampleIndex, bool recordHits)
                {
                    var hitsU = 0L;
                    var a0 = GC.GetAllocatedBytesForCurrentThread();
                    var t0 = Stopwatch.GetTimestamp();
                    for (var i = 0; i < UntypedQueriesPerTick; i++)
                    {
                        untypedSet.Clear();
                        lookup.GetEntitiesInRange(untypedAnchors[i], UntypedRange, untypedSet,
                            LookupFlags.Dynamic | LookupFlags.Static | LookupFlags.Approximate);
                        if (recordHits) hitsU += untypedSet.Count;
                    }
                    var t1 = Stopwatch.GetTimestamp();
                    var a1 = GC.GetAllocatedBytesForCurrentThread();
                    var untypedUs = TicksToUs(t1 - t0);
                    var untypedAlloc = Math.Max(0, a1 - a0);

                    var hitsF = 0L;
                    a0 = GC.GetAllocatedBytesForCurrentThread();
                    t0 = Stopwatch.GetTimestamp();
                    for (var i = 0; i < FactionQueriesPerTick; i++)
                    {
                        factionSet.Clear();
                        lookup.GetEntitiesInRange<NpcFactionMemberComponent>(
                            factionCoords[i], TypedRange, factionSet, LookupFlags.Uncontained);
                        if (recordHits) hitsF += factionSet.Count;
                    }
                    t1 = Stopwatch.GetTimestamp();
                    a1 = GC.GetAllocatedBytesForCurrentThread();
                    var factionUs = TicksToUs(t1 - t0);
                    var factionAlloc = Math.Max(0, a1 - a0);

                    var hitsE = 0L;
                    a0 = GC.GetAllocatedBytesForCurrentThread();
                    t0 = Stopwatch.GetTimestamp();
                    for (var i = 0; i < EdibleQueriesPerTick; i++)
                    {
                        edibleSet.Clear();
                        lookup.GetEntitiesInRange(typeof(EdibleComponent), _edibleCoords[i], TypedRange, edibleSet);
                        if (recordHits) hitsE += edibleSet.Count;
                    }
                    t1 = Stopwatch.GetTimestamp();
                    a1 = GC.GetAllocatedBytesForCurrentThread();
                    var edibleUs = TicksToUs(t1 - t0);
                    var edibleAlloc = Math.Max(0, a1 - a0);

                    if (samples == null || allocs == null || sampleIndex < 0)
                        return;

                    samples[0][sampleIndex] = untypedUs;
                    samples[1][sampleIndex] = factionUs;
                    samples[2][sampleIndex] = edibleUs;
                    samples[3][sampleIndex] = untypedUs + factionUs + edibleUs;
                    allocs[0] += untypedAlloc;
                    allocs[1] += factionAlloc;
                    allocs[2] += edibleAlloc;
                    allocs[3] += untypedAlloc + factionAlloc + edibleAlloc;

                    if (recordHits)
                    {
                        categoryHits[0] += hitsU;
                        categoryHits[1] += hitsF;
                        categoryHits[2] += hitsE;
                        categoryHits[3] += hitsU + hitsF + hitsE;
                        categoryQueryCounts[0] += UntypedQueriesPerTick;
                        categoryQueryCounts[1] += FactionQueriesPerTick;
                        categoryQueryCounts[2] += EdibleQueriesPerTick;
                        categoryQueryCounts[3] += UntypedQueriesPerTick + FactionQueriesPerTick + EdibleQueriesPerTick;
                    }
                }

                for (var w = 0; w < scenarioBWarmupTicks; w++)
                    RunQueryBatch(null, null, -1, false);

                counters.Reset();
                for (var t = 0; t < _measureTicks; t++)
                    RunQueryBatch(categorySamples, categoryAllocs, t, true);

                var queryStats = new BenchStats[4];
                for (var c = 0; c < 4; c++)
                    queryStats[c] = new BenchStats(queryLabels[c], categorySamples[c], categoryAllocs[c]);
                queryStatsByMode[mode] = queryStats;

                if (mode == 0)
                {
                    baselineHits = new long[4][];
                    for (var c = 0; c < 4; c++)
                        baselineHits[c] = new[] { categoryHits[c] };
                }
                else if (baselineHits != null)
                {
                    for (var c = 0; c < 4; c++)
                    {
                        if (categoryHits[c] != baselineHits[c][0])
                            throw new InvalidOperationException(
                                $"Scenario B hits mismatch at mode {mode}, category {c}: expected {baselineHits[c][0]}, got {categoryHits[c]}");
                    }
                }

                Console.WriteLine($"--- Scenario B | mode {mode} ({ModeDescription(mode)}) ---");
                Console.WriteLine($"{"Category",-58} | {"mean us",9} | {"p50 us",8} | {"p95 us",8} | {"p99 us",8} | {"max us",8} | {"us/query",8} | {"hits/t",7} | {"alloc B/t",10}");
                Console.WriteLine(new string('-', 148));
                for (var c = 0; c < 4; c++)
                {
                    var st = queryStats[c];
                    var qPerTick = c == 0 ? UntypedQueriesPerTick
                        : c == 1 ? FactionQueriesPerTick
                        : c == 2 ? EdibleQueriesPerTick
                        : UntypedQueriesPerTick + FactionQueriesPerTick + EdibleQueriesPerTick;
                    var hitsPerTick = (double) categoryHits[c] / Math.Max(1, _measureTicks);
                    Console.WriteLine($"{st.Name,-58} | {st.Mean,9:F1} | {st.P50,8:F1} | {st.P95,8:F1} | {st.P99,8:F1} | {st.Max,8:F1} | {st.Mean / qPerTick,8:F3} | {hitsPerTick,7:F1} | {st.AllocPerTick,10:F0}");
                }
                Console.WriteLine($"Scenario B details: queries/tick={UntypedQueriesPerTick + FactionQueriesPerTick + EdibleQueriesPerTick}; totalHits: untyped={categoryHits[0]} ({(double) categoryHits[0] / Math.Max(1, categoryQueryCounts[0]):F2}/q), faction={categoryHits[1]} ({(double) categoryHits[1] / Math.Max(1, categoryQueryCounts[1]):F2}/q), edible={categoryHits[2]} ({(double) categoryHits[2] / Math.Max(1, categoryQueryCounts[2]):F2}/q)");
                counters.Print($"Scenario B, mode={mode}");
                counters.AssertBackend($"Scenario B, mode={mode}", mode, 0, lookupOnly: true);
                Console.WriteLine();
            }

            Console.WriteLine(new string('=', 118));
            Console.WriteLine($"=== Scenario B comparison — EntityLookup (mean us; speedup vs mode 0; warmup={scenarioBWarmupTicks}, iters={_measureTicks}) ===");
            Console.WriteLine($"{"Category",-58} | {"mode0",9} | {"mode3",9} | {"mode2",9} | {"mode1",9} | {"mode3 spd",9} | {"mode2 spd",9} | {"mode1 spd",9}");
            Console.WriteLine(new string('-', 148));
            for (var c = 0; c < 4; c++)
            {
                var m0 = queryStatsByMode[0][c].Mean;
                var m3 = queryStatsByMode[3][c].Mean;
                var m2 = queryStatsByMode[2][c].Mean;
                var m1 = queryStatsByMode[1][c].Mean;
                var spd3 = m3 > 0 ? m0 / m3 : 0.0;
                var spd2 = m2 > 0 ? m0 / m2 : 0.0;
                var spd1 = m1 > 0 ? m0 / m1 : 0.0;
                Console.WriteLine($"{queryLabels[c],-58} | {m0,9:F1} | {m3,9:F1} | {m2,9:F1} | {m1,9:F1} | {spd3,8:F2}x | {spd2,8:F2}x | {spd1,8:F2}x");
            }
            Console.WriteLine();
        }

        private void RunNativeIsolatedCompare(NativeCompareCounters counters)
        {
            const float dt = 1f / 20f;
            const int substeps = 2;
            var configs = new[]
            {
                (Threads: 6, Label: "20 Hz / 2 substeps / threads=6"),
                (Threads: 1, Label: "20 Hz / 2 substeps / threads=1"),
            };
            var modes = new[] { 0, 3, 2 };

            foreach (var cfg in configs)
            {
                ConfigureThreads(cfg.Threads, 20);
                ValidateConfig(cfg.Threads, substeps, 20);

                Console.WriteLine(new string('=', 118));
                Console.WriteLine($"Isolated phase compare | {cfg.Label} | warmup={_warmupTicks}, iters={_measureTicks}; samples per tick (summed over {substeps} substeps), us");
                Console.WriteLine("Solve.ParallelMath calls SharedPhysicsSystem.TrySolveIslandsNative (mode 0 baseline job; modes 3/2 native hook including pack/copyback).");
                Console.WriteLine("Broadphase.ParallelQuery runs the single-pass contact job with prepared static trees when native static broadphase is enabled.");
                Console.WriteLine();

                var bpStatsByMode = new Dictionary<int, SubPhaseStats>();
                var solveStatsByMode = new Dictionary<int, SubPhaseStats>();

                foreach (var mode in modes)
                {
                    _cfg.SetCVar(PhysicsNativeCVars.BroadphaseNative, mode);
                    _cfg.SetCVar(PhysicsNativeCVars.SolverNative, mode);
                    ResetScene(_trackedBodies, _xformSys, _physics);

                    var bpTimes = new double[3];
                    var bpCur = new long[3];
                    var bpAll = new long[3];
                    var solveTimes = new double[6];
                    var solveCur = new long[6];
                    var solveAll = new long[6];

                    for (var w = 0; w < _warmupTicks; w++)
                    {
                        _timing.CurTick = new GameTick(_timing.CurTick.Value + 1);
                        PrepareTick(_trackedBodies, _physics, _xformSys, w);
                        Array.Clear(bpTimes);
                        Array.Clear(bpCur);
                        Array.Clear(bpAll);
                        Array.Clear(solveTimes);
                        Array.Clear(solveCur);
                        Array.Clear(solveAll);
                        RunNativeSplitTick(dt, substeps, bpTimes, bpCur, bpAll, solveTimes, solveCur, solveAll);
                    }

                    counters.Reset();
                    var bpParallelSamples = new double[_measureTicks];
                    var solveMathSamples = new double[_measureTicks];
                    var bpCurTotal = 0L;
                    var bpAllTotal = 0L;
                    var solveCurTotal = 0L;
                    var solveAllTotal = 0L;

                    for (var t = 0; t < _measureTicks; t++)
                    {
                        _timing.CurTick = new GameTick(_timing.CurTick.Value + 1);
                        PrepareTick(_trackedBodies, _physics, _xformSys, _warmupTicks + t);
                        Array.Clear(bpTimes);
                        Array.Clear(bpCur);
                        Array.Clear(bpAll);
                        Array.Clear(solveTimes);
                        Array.Clear(solveCur);
                        Array.Clear(solveAll);
                        RunNativeSplitTick(dt, substeps, bpTimes, bpCur, bpAll, solveTimes, solveCur, solveAll);

                        bpParallelSamples[t] = bpTimes[1];
                        solveMathSamples[t] = solveTimes[2];
                        bpCurTotal += bpCur[1];
                        bpAllTotal += bpAll[1];
                        solveCurTotal += solveCur[2];
                        solveAllTotal += solveAll[2];
                    }

                    var bpStats = new SubPhaseStats("Broadphase.ParallelQuery", bpParallelSamples, bpCurTotal, bpAllTotal);
                    var solveStats = new SubPhaseStats("Solve.ParallelMath", solveMathSamples, solveCurTotal, solveAllTotal);
                    bpStatsByMode[mode] = bpStats;
                    solveStatsByMode[mode] = solveStats;

                    Console.WriteLine($"--- {cfg.Label} | mode {mode} ({ModeDescription(mode)}) ---");
                    Console.WriteLine($"{"Phase",-24} | {"mean us",9} | {"p50 us",9} | {"p95 us",9} | {"p99 us",9} | {"max us",9} | {"curThread B/t",14} | {"allThreads B/t",14}");
                    Console.WriteLine(new string('-', 130));
                    Console.WriteLine($"{bpStats.Name,-24} | {bpStats.Mean,9:F1} | {bpStats.P50,9:F1} | {bpStats.P95,9:F1} | {bpStats.P99,9:F1} | {bpStats.Max,9:F1} | {bpStats.CurAllocPerTick,14:F0} | {bpStats.AllAllocPerTick,14:F0}");
                    Console.WriteLine($"{solveStats.Name,-24} | {solveStats.Mean,9:F1} | {solveStats.P50,9:F1} | {solveStats.P95,9:F1} | {solveStats.P99,9:F1} | {solveStats.Max,9:F1} | {solveStats.CurAllocPerTick,14:F0} | {solveStats.AllAllocPerTick,14:F0}");
                    counters.Print($"{cfg.Label}, isolated mode={mode}");
                    counters.AssertBackend($"{cfg.Label}, isolated mode={mode}", mode, mode);
                    Console.WriteLine();
                }

                Console.WriteLine($"=== Isolated phase comparison — {cfg.Label} (mean us; speedup vs mode 0) ===");
                Console.WriteLine($"{"Phase",-24} | {"mode0 mean",10} | {"mode3 mean",10} | {"mode2 mean",10} | {"mode3 spd",8} | {"mode2 spd",8}");
                Console.WriteLine(new string('-', 98));
                foreach (var (name, statsByMode) in new[]
                         {
                             ("Broadphase.ParallelQuery", bpStatsByMode),
                             ("Solve.ParallelMath", solveStatsByMode),
                         })
                {
                    var a = statsByMode[0].Mean;
                    var b3 = statsByMode[3].Mean;
                    var b2 = statsByMode[2].Mean;
                    var spd3 = b3 > 0 ? a / b3 : 0.0;
                    var spd2 = b2 > 0 ? a / b2 : 0.0;
                    Console.WriteLine($"{name,-24} | {a,10:F1} | {b3,10:F1} | {b2,10:F1} | {spd3,7:F2}x | {spd2,7:F2}x");
                }
                Console.WriteLine();
            }
        }

        private void RunNativeSplitTick(
            float dt,
            int substeps,
            double[] bpTimes,
            long[] bpCur,
            long[] bpAll,
            double[] solveTimes,
            long[] solveCur,
            long[] solveAll)
        {
            var frameTime = dt / substeps;
            var effectiveCurTime = _timing.CurTime;
            _physics.EffectiveCurTime = effectiveCurTime;
            for (var s = 0; s < substeps; s++)
            {
                var updateBefore = new PhysicsUpdateBeforeSolveEvent(false, frameTime);
                _harness.RaiseBefore(ref updateBefore);
                RunSplitBroadphaseStep(frameTime, bpTimes, bpCur, bpAll);
                _harness.CollideContacts();
                RunSplitStep(frameTime, false, solveTimes, solveCur, solveAll, captureIslands: false);
                var updateAfter = new PhysicsUpdateAfterSolveEvent(false, frameTime);
                _harness.RaiseAfter(ref updateAfter);
                effectiveCurTime += TimeSpan.FromSeconds(frameTime);
                _physics.EffectiveCurTime = effectiveCurTime;
            }
            _physics.EffectiveCurTime = null;
        }

        public void Run()
        {
            Console.WriteLine(new string('=', 118));
            Console.WriteLine($"=== PHYSICS_SUBPROFILE deep diagnostics | warmup={_warmupTicks}, iters={_measureTicks}, Part C warmup={PartCWarmupTicks}, iters={PartCIters} ===");
            Console.WriteLine("Timing samples are per tick (summed over 2 substeps/tick) in microseconds (us); curThread B/t=GC.GetAllocatedBytesForCurrentThread(), allThreads B/t=GC.GetTotalAllocatedBytes(true).");
            Console.WriteLine();
            RunPartA();
            RunPartB();
            RunPartC();
        }

        private void RunSplitJob(IParallelRobustJob job, int count)
        {
            // SetMaxThreads may reject a limit below the pool minimum.
            if (_parallel.ParallelProcessCount == 1)
                _parallel.ProcessSerialNow(job, count);
            else
                _parallel.ProcessNow(job, count);
        }

        private void ConfigureThreads(int threads, int netTickrate)
        {
            _cfg.SetCVar(CVars.TargetMinimumTickrate, TargetMinTickrate);
            _cfg.SetCVar(CVars.NetTickrate, netTickrate);
            _cfg.SetCVar(CVars.ThreadParallelCount, threads);
            System.Threading.ThreadPool.GetMaxThreads(out var workerLimit, out _);
            Console.WriteLine($"Requested parallelism={threads}, thread pool worker limit={workerLimit}");
        }

        private void ValidateConfig(int threads, int expectedSubsteps, int expectedTickRate)
        {
            var actualSubsteps = _harness.GetSubsteps();
            var actualParallel = _parallel.ParallelProcessCount;
            var actualTickRate = _timing.TickRate;
            if (actualSubsteps != expectedSubsteps)
                throw new Exception($"Subprofile threads={threads}: expected _substeps={expectedSubsteps}, got {actualSubsteps}");
            if (actualParallel != threads)
                throw new Exception($"Subprofile threads={threads}: expected ParallelProcessCount={threads}, got {actualParallel}");
            if (actualTickRate != expectedTickRate)
                throw new Exception($"Subprofile threads={threads}: expected TickRate={expectedTickRate}, got {actualTickRate}");
        }

        private void RunPartA()
        {
            Console.WriteLine(new string('=', 118));
            Console.WriteLine("Part A — Solve subphase profile (20 Hz / 2 substeps)");
            Console.WriteLine();

            var results = new List<SubProfileConfigResult>(2);
            foreach (var threads in new[] { 1, 6 })
            {
                ConfigureThreads(threads, 20);
                ValidateConfig(threads, 2, 20);

                const float dt = 1f / 20f;
                const int substeps = 2;
                var frameTime = dt / substeps;

                Console.WriteLine(new string('=', 118));
                Console.WriteLine($"Part A — Solve subphases | Config: 20 Hz (2 substeps), threads={threads} | dt={dt:F4}s, NetTickrate={_timing.TickRate}, TargetMinimumTickrate={TargetMinTickrate}, substeps={_harness.GetSubsteps()}, ThreadParallelCount={_parallel.ParallelProcessCount}, ParallelProcessCount={_parallel.ParallelProcessCount}");
                Console.WriteLine($"warmup={_warmupTicks} ticks, measure={_measureTicks} ticks; samples are per tick (summed over {substeps} substep(s)/tick), us; alloc is per tick.");
                Console.WriteLine("Subphase scope: BuildIslands | Prep (offsets+UpdateLerpData+EnsureCapacity+sleep clear+SolverData/job setup) | ParallelMath (ProcessNow) | UpdateBodies (serial) | SleepBodies (serial) | Return+Cleanup (ReturnIsland+Cleanup+auto ClearForces+_invDt0).");
                Console.WriteLine();

                // State parity check from a reset scene with identical body + contact + invDt0 state.
                RunStateParityForCurrentConfig(threads, frameTime);

                // Control timing: real engine Step timed per tick over the same full manual tick workload.
                ResetScene(_trackedBodies, _xformSys, _physics);
                var scratchTimes = new double[6];
                var scratchCur = new long[6];
                var scratchAll = new long[6];
                for (var w = 0; w < _warmupTicks; w++)
                {
                    _timing.CurTick = new GameTick(_timing.CurTick.Value + 1);
                    PrepareTick(_trackedBodies, _physics, _xformSys, w);
                    var dummyMove = 0.0;
                    _harness.RunManualTick(dt, substeps, null, null, -1, ref dummyMove);
                }

                var controlSamples = new double[SubProfileControlTicks];
                long controlAlloc = 0;
                for (var t = 0; t < SubProfileControlTicks; t++)
                {
                    _timing.CurTick = new GameTick(_timing.CurTick.Value + 1);
                    PrepareTick(_trackedBodies, _physics, _xformSys, _warmupTicks + t);
                    var us = RunEngineManualTickTimedStep(dt, substeps, out var alloc);
                    controlSamples[t] = us;
                    controlAlloc += alloc;
                }
                var controlStats = new BenchStats("Control Step", controlSamples, controlAlloc);

                // Measurement: split Solve path, full manual tick workload.
                ResetScene(_trackedBodies, _xformSys, _physics);
                Array.Clear(scratchTimes, 0, 6);
                Array.Clear(scratchCur, 0, 6);
                Array.Clear(scratchAll, 0, 6);
                for (var w = 0; w < _warmupTicks; w++)
                {
                    _timing.CurTick = new GameTick(_timing.CurTick.Value + 1);
                    PrepareTick(_trackedBodies, _physics, _xformSys, w);
                    RunSplitSolveManualTick(dt, substeps, scratchTimes, scratchCur, scratchAll, -1);
                }

                var phaseSamples = new double[6][];
                for (var p = 0; p < 6; p++)
                    phaseSamples[p] = new double[_measureTicks];
                var totalSamples = new double[_measureTicks];
                var curAllocTotals = new long[6];
                var allAllocTotals = new long[6];
                var awakeSamples = new int[_measureTicks];
                var contactSamples = new int[_measureTicks];
                _islandStats = null;

                var tickTimes = new double[6];
                var tickCur = new long[6];
                var tickAll = new long[6];
                for (var t = 0; t < _measureTicks; t++)
                {
                    _timing.CurTick = new GameTick(_timing.CurTick.Value + 1);
                    PrepareTick(_trackedBodies, _physics, _xformSys, _warmupTicks + t);
                    Array.Clear(tickTimes, 0, 6);
                    Array.Clear(tickCur, 0, 6);
                    Array.Clear(tickAll, 0, 6);
                    RunSplitSolveManualTick(dt, substeps, tickTimes, tickCur, tickAll, t);

                    var tickTotal = 0.0;
                    for (var p = 0; p < 6; p++)
                    {
                        phaseSamples[p][t] = tickTimes[p];
                        curAllocTotals[p] += tickCur[p];
                        allAllocTotals[p] += tickAll[p];
                        tickTotal += tickTimes[p];
                    }
                    totalSamples[t] = tickTotal;
                    awakeSamples[t] = _physics.AwakeBodies.Count;
                    contactSamples[t] = _harness.GetContactCount();
                }

                var phaseStats = new SubPhaseStats[6];
                for (var p = 0; p < 6; p++)
                    phaseStats[p] = new SubPhaseStats(SolveSubphaseNames[p], phaseSamples[p], curAllocTotals[p], allAllocTotals[p]);

                var totalCur = 0L;
                var totalAll = 0L;
                for (var p = 0; p < 6; p++)
                {
                    totalCur += curAllocTotals[p];
                    totalAll += allAllocTotals[p];
                }
                var totalStats = new SubPhaseStats("Solve total", totalSamples, totalCur, totalAll);

                double awakeAvg = 0, contactAvg = 0;
                int awakeMin = int.MaxValue, awakeMax = 0;
                int contactMin = int.MaxValue, contactMax = 0;
                for (var t = 0; t < _measureTicks; t++)
                {
                    awakeAvg += awakeSamples[t];
                    contactAvg += contactSamples[t];
                    awakeMin = Math.Min(awakeMin, awakeSamples[t]);
                    awakeMax = Math.Max(awakeMax, awakeSamples[t]);
                    contactMin = Math.Min(contactMin, contactSamples[t]);
                    contactMax = Math.Max(contactMax, contactSamples[t]);
                }
                awakeAvg = _measureTicks > 0 ? awakeAvg / _measureTicks : 0;
                contactAvg = _measureTicks > 0 ? contactAvg / _measureTicks : 0;

                Console.WriteLine($"Steady-state scene during measure ({_measureTicks} ticks): AwakeBodies min/avg/max={awakeMin}/{awakeAvg:F1}/{awakeMax}, ActiveContacts min/avg/max={contactMin}/{contactAvg:F1}/{contactMax}");
                if (_islandStats != null)
                    PrintIslandStats(_islandStats);
                Console.WriteLine();
                PrintSubPhaseHeader("% Solve");
                for (var p = 0; p < 6; p++)
                    PrintSubPhaseRow(phaseStats[p], totalStats.Mean, "% Solve");
                Console.WriteLine(new string('-', 118));
                PrintSubPhaseRow(totalStats, totalStats.Mean, "% Solve");
                Console.WriteLine(new string('-', 118));

                var delta = controlStats.Mean - totalStats.Mean;
                var ratio = totalStats.Mean > 0 ? controlStats.Mean / totalStats.Mean : 0.0;
                var pct = totalStats.Mean > 0 ? delta / totalStats.Mean * 100.0 : 0.0;
                var p50Delta = controlStats.P50 - totalStats.P50;
                var p50Pct = totalStats.P50 > 0 ? p50Delta / totalStats.P50 * 100.0 : 0.0;
                Console.WriteLine($"Control check (Step only): split Solve mean={totalStats.Mean:F1} us, engine Step mean={controlStats.Mean:F1} us, delta={delta:+0.0;-0.0;0.0} us ({pct:+0.0;-0.0;0.0}%), ratio={ratio:F3}x; p50 split={totalStats.P50:F1} us, engine Step p50={controlStats.P50:F1} us, p50 delta={p50Delta:+0.0;-0.0;0.0} us ({p50Pct:+0.0;-0.0;0.0}%)");
                Console.WriteLine();

                results.Add(new SubProfileConfigResult
                {
                    Threads = threads,
                    Phases = phaseStats,
                    Total = totalStats,
                    Substeps = substeps,
                });
            }

            if (results.Count >= 2)
            {
                var fromStats = new SubPhaseStats[7];
                var toStats = new SubPhaseStats[7];
                var names = new string[7];
                for (var p = 0; p < 6; p++)
                {
                    names[p] = SolveSubphaseNames[p];
                    fromStats[p] = results[0].Phases[p];
                    toStats[p] = results[1].Phases[p];
                }
                names[6] = "Solve total";
                fromStats[6] = results[0].Total;
                toStats[6] = results[1].Total;
                PrintScalingTable("Part A — Solve subphase thread scaling (threads=1 -> threads=6, 20 Hz / 2 substeps)", "threads=1", "threads=6", names, fromStats, toStats);
            }
        }

        private void RunPartB()
        {
            Console.WriteLine(new string('=', 118));
            Console.WriteLine("Part B — Broadphase subphase profile (FindNewContacts split, 20 Hz / 2 substeps)");
            Console.WriteLine();

            var results = new List<SubProfileConfigResult>(2);
            foreach (var threads in new[] { 1, 6 })
            {
                ConfigureThreads(threads, 20);
                ValidateConfig(threads, 2, 20);

                const float dt = 1f / 20f;
                const int substeps = 2;

                // Broadphase control: real FindNewContacts timed inside the same full manual tick workload.
                ResetScene(_trackedBodies, _xformSys, _physics);
                for (var w = 0; w < _warmupTicks; w++)
                {
                    _timing.CurTick = new GameTick(_timing.CurTick.Value + 1);
                    PrepareTick(_trackedBodies, _physics, _xformSys, w);
                    var dummyMove = 0.0;
                    _harness.RunManualTick(dt, substeps, null, null, -1, ref dummyMove);
                }

                var controlSamples = new double[SubProfileControlTicks];
                long controlAlloc = 0;
                for (var t = 0; t < SubProfileControlTicks; t++)
                {
                    _timing.CurTick = new GameTick(_timing.CurTick.Value + 1);
                    PrepareTick(_trackedBodies, _physics, _xformSys, _warmupTicks + t);
                    controlSamples[t] = RunEngineManualTickTimedBroadphase(dt, substeps, out var alloc);
                    controlAlloc += alloc;
                }
                var controlStats = new BenchStats("Control FindNewContacts", controlSamples, controlAlloc);

                // Split Broadphase measurement.
                ResetScene(_trackedBodies, _xformSys, _physics);
                var scratchTimes = new double[3];
                var scratchCur = new long[3];
                var scratchAll = new long[3];
                for (var w = 0; w < _warmupTicks; w++)
                {
                    _timing.CurTick = new GameTick(_timing.CurTick.Value + 1);
                    PrepareTick(_trackedBodies, _physics, _xformSys, w);
                    Array.Clear(scratchTimes, 0, 3);
                    Array.Clear(scratchCur, 0, 3);
                    Array.Clear(scratchAll, 0, 3);
                    RunSplitBroadphaseManualTick(dt, substeps, scratchTimes, scratchCur, scratchAll);
                }

                var phaseSamples = new double[3][];
                for (var p = 0; p < 3; p++)
                    phaseSamples[p] = new double[_measureTicks];
                var totalSamples = new double[_measureTicks];
                var curAllocTotals = new long[3];
                var allAllocTotals = new long[3];
                var tickTimes = new double[3];
                var tickCur = new long[3];
                var tickAll = new long[3];
                long totalPairs = 0;

                for (var t = 0; t < _measureTicks; t++)
                {
                    _timing.CurTick = new GameTick(_timing.CurTick.Value + 1);
                    PrepareTick(_trackedBodies, _physics, _xformSys, _warmupTicks + t);
                    Array.Clear(tickTimes, 0, 3);
                    Array.Clear(tickCur, 0, 3);
                    Array.Clear(tickAll, 0, 3);
                    totalPairs += RunSplitBroadphaseManualTick(dt, substeps, tickTimes, tickCur, tickAll);

                    var tickTotal = 0.0;
                    for (var p = 0; p < 3; p++)
                    {
                        phaseSamples[p][t] = tickTimes[p];
                        curAllocTotals[p] += tickCur[p];
                        allAllocTotals[p] += tickAll[p];
                        tickTotal += tickTimes[p];
                    }
                    totalSamples[t] = tickTotal;
                }

                var phaseStats = new SubPhaseStats[3];
                for (var p = 0; p < 3; p++)
                    phaseStats[p] = new SubPhaseStats(BroadphaseSubphaseNames[p], phaseSamples[p], curAllocTotals[p], allAllocTotals[p]);

                var totalCur = 0L;
                var totalAll = 0L;
                for (var p = 0; p < 3; p++)
                {
                    totalCur += curAllocTotals[p];
                    totalAll += allAllocTotals[p];
                }
                var totalStats = new SubPhaseStats("Broadphase total", totalSamples, totalCur, totalAll);
                var pairsPerSubstep = (double) totalPairs / Math.Max(1, _measureTicks * substeps);

                Console.WriteLine(new string('=', 118));
                Console.WriteLine($"Part B — Broadphase subphases | Config: 20 Hz (2 substeps), threads={threads} | dt={dt:F4}s, NetTickrate={_timing.TickRate}, substeps={_harness.GetSubsteps()}, ThreadParallelCount={_parallel.ParallelProcessCount}, ParallelProcessCount={_parallel.ParallelProcessCount}");
                Console.WriteLine($"warmup={_warmupTicks} ticks, measure={_measureTicks} ticks; samples are per tick (summed over {substeps} substep(s)/tick), us; alloc is per tick.");
                Console.WriteLine("Subphase scope: GridAndCopy (frameTime+Pairs clear+FindGridContacts+HandleGridCollisions+MoveBuffer->job copy) | ParallelQuery (ProcessNow) | AddPairs (pair loop+Wake/AddPair+MoveBuffer/MovedGrids clear).");
                Console.WriteLine($"avg Pairs/substep={pairsPerSubstep:F2}, avg Pairs/tick={pairsPerSubstep * substeps:F2} (total pairs generated during measure={totalPairs})");
                Console.WriteLine();
                PrintSubPhaseHeader("% Broadphase");
                for (var p = 0; p < 3; p++)
                    PrintSubPhaseRow(phaseStats[p], totalStats.Mean, "% Broadphase");
                Console.WriteLine(new string('-', 118));
                PrintSubPhaseRow(totalStats, totalStats.Mean, "% Broadphase");
                Console.WriteLine(new string('-', 118));

                var delta = controlStats.Mean - totalStats.Mean;
                var ratio = totalStats.Mean > 0 ? controlStats.Mean / totalStats.Mean : 0.0;
                var pct = totalStats.Mean > 0 ? delta / totalStats.Mean * 100.0 : 0.0;
                var p50Delta = controlStats.P50 - totalStats.P50;
                var p50Pct = totalStats.P50 > 0 ? p50Delta / totalStats.P50 * 100.0 : 0.0;
                Console.WriteLine($"Control check (FindNewContacts only): split mean={totalStats.Mean:F1} us, engine FindNewContacts mean={controlStats.Mean:F1} us, delta={delta:+0.0;-0.0;0.0} us ({pct:+0.0;-0.0;0.0}%), ratio={ratio:F3}x; p50 split={totalStats.P50:F1} us, engine p50={controlStats.P50:F1} us, p50 delta={p50Delta:+0.0;-0.0;0.0} us ({p50Pct:+0.0;-0.0;0.0}%)");
                Console.WriteLine();

                results.Add(new SubProfileConfigResult
                {
                    Threads = threads,
                    Phases = phaseStats,
                    Total = totalStats,
                    Substeps = substeps,
                    PairsPerSubstep = pairsPerSubstep,
                    PairsPerTick = pairsPerSubstep * substeps,
                });
            }

            if (results.Count >= 2)
            {
                var fromStats = new SubPhaseStats[4];
                var toStats = new SubPhaseStats[4];
                var names = new string[4];
                for (var p = 0; p < 3; p++)
                {
                    names[p] = BroadphaseSubphaseNames[p];
                    fromStats[p] = results[0].Phases[p];
                    toStats[p] = results[1].Phases[p];
                }
                names[3] = "Broadphase total";
                fromStats[3] = results[0].Total;
                toStats[3] = results[1].Total;
                PrintScalingTable("Part B — Broadphase subphase thread scaling (threads=1 -> threads=6, 20 Hz / 2 substeps)", "threads=1", "threads=6", names, fromStats, toStats);
            }
        }

        private void RunSplitSolveManualTick(
            float dt,
            int substeps,
            double[] tickTimes,
            long[] tickCur,
            long[] tickAll,
            int tickIndexForCapture)
        {
            var frameTime = dt / substeps;
            var effectiveCurTime = _timing.CurTime;
            _physics.EffectiveCurTime = effectiveCurTime;
            for (var s = 0; s < substeps; s++)
            {
                var updateBefore = new PhysicsUpdateBeforeSolveEvent(false, frameTime);
                _harness.RaiseBefore(ref updateBefore);

                _harness.FindNewContacts();
                _harness.CollideContacts();

                RunSplitStep(frameTime, false, tickTimes, tickCur, tickAll,
                    captureIslands: tickIndexForCapture == 0 && s == 0);

                var updateAfter = new PhysicsUpdateAfterSolveEvent(false, frameTime);
                _harness.RaiseAfter(ref updateAfter);

                effectiveCurTime += TimeSpan.FromSeconds(frameTime);
                _physics.EffectiveCurTime = effectiveCurTime;
            }
            _physics.EffectiveCurTime = null;
        }

        private void RunSplitStep(
            float frameTime,
            bool prediction,
            double[] phaseTimes,
            long[] phaseCurAlloc,
            long[] phaseAllAlloc,
            bool captureIslands)
        {
            var invDt = frameTime > 0.0f ? 1.0f / frameTime : 0.0f;
            var dtRatio = _solve.GetInvDt0(_physics) * frameTime;

            // 0: BuildIslands
            var c0 = GC.GetAllocatedBytesForCurrentThread();
            var a0 = GC.GetTotalAllocatedBytes(true);
            var t0 = Stopwatch.GetTimestamp();
            _solve.Islands.Clear();
            _solve.BuildIslands(prediction);
            var t1 = Stopwatch.GetTimestamp();
            var a1 = GC.GetTotalAllocatedBytes(true);
            var c1 = GC.GetAllocatedBytesForCurrentThread();
            phaseTimes[0] += TicksToUs(t1 - t0);
            phaseCurAlloc[0] += Math.Max(0L, c1 - c0);
            phaseAllAlloc[0] += Math.Max(0L, a1 - a0);

            // 1: Prep (offset, lerp, solver data, job setup, array clear)
            var islands = _solve.Islands;
            var span = CollectionsMarshal.AsSpan(islands);
            c0 = GC.GetAllocatedBytesForCurrentThread();
            a0 = GC.GetTotalAllocatedBytes(true);
            t0 = Stopwatch.GetTimestamp();
            var totalBodies = 0;
            for (var i = 0; i < span.Length; i++)
            {
                ref var island = ref span[i];
                island.Offset = totalBodies;
                _solve.UpdateLerpData(island.Bodies);
                totalBodies += island.Bodies.Count;
            }

            _solve.SolveJobEnsureCapacity(totalBodies);
            var job = _solve.SolveJob;
            var solvedPositions = _solve.GetSolvedPositions(job);
            var solvedAngles = _solve.GetSolvedAngles(job);
            var linearVelocities = _solve.GetLinearVelocities(job);
            var angularVelocities = _solve.GetAngularVelocities(job);
            var sleepStatus = _solve.GetSleepStatus(job);
            Array.Clear(sleepStatus, 0, totalBodies);

            var data = new SolverData(
                frameTime,
                dtRatio,
                invDt,
                _solve.GetWarmStarting(_physics),
                _solve.GetMaxLinearCorrection(_physics),
                _solve.GetMaxAngularCorrection(_physics),
                _solve.GetVelocityIterations(_physics),
                _solve.GetPositionIterations(_physics),
                _solve.GetMaxLinearVelocity(_physics),
                _solve.GetMaxAngularVelocity(_physics),
                _solve.GetMaxTranslationPerTick(_physics),
                _solve.GetMaxRotationPerTick(_physics),
                _solve.GetSleepAllowed(_physics),
                _solve.GetAngularToleranceSqr(_physics),
                _solve.GetLinearToleranceSqr(_physics),
                _solve.GetTimeToSleep(_physics),
                _solve.GetVelocityThreshold(_physics),
                _solve.GetBaumgarte(_physics));
            _solve.SolveJobSetSystem(job, _physics);
            _solve.SolveJobSetData(job, data);
            _solve.SolveJobSetPrediction(job, prediction);
            t1 = Stopwatch.GetTimestamp();
            a1 = GC.GetTotalAllocatedBytes(true);
            c1 = GC.GetAllocatedBytesForCurrentThread();
            phaseTimes[1] += TicksToUs(t1 - t0);
            phaseCurAlloc[1] += Math.Max(0L, c1 - c0);
            phaseAllAlloc[1] += Math.Max(0L, a1 - a0);

            // 2: ParallelMath (shared native hook; falls back to the baseline job for mode 0)
            c0 = GC.GetAllocatedBytesForCurrentThread();
            a0 = GC.GetTotalAllocatedBytes(true);
            t0 = Stopwatch.GetTimestamp();
            if (!_physics.TrySolveIslandsNative(frameTime, dtRatio, invDt, prediction, in data, span.Length,
                    totalBodies, solvedPositions, solvedAngles, linearVelocities, angularVelocities, sleepStatus))
            {
                RunSplitJob(_solve.SolveJobInterface, span.Length);
            }
            t1 = Stopwatch.GetTimestamp();
            a1 = GC.GetTotalAllocatedBytes(true);
            c1 = GC.GetAllocatedBytesForCurrentThread();
            phaseTimes[2] += TicksToUs(t1 - t0);
            phaseCurAlloc[2] += Math.Max(0L, c1 - c0);
            phaseAllAlloc[2] += Math.Max(0L, a1 - a0);

            // 3: UpdateBodies (serial loop)
            c0 = GC.GetAllocatedBytesForCurrentThread();
            a0 = GC.GetTotalAllocatedBytes(true);
            t0 = Stopwatch.GetTimestamp();
            for (var i = 0; i < span.Length; i++)
            {
                _solve.UpdateBodies(in span[i], solvedPositions, solvedAngles, linearVelocities, angularVelocities);
            }
            t1 = Stopwatch.GetTimestamp();
            a1 = GC.GetTotalAllocatedBytes(true);
            c1 = GC.GetAllocatedBytesForCurrentThread();
            phaseTimes[3] += TicksToUs(t1 - t0);
            phaseCurAlloc[3] += Math.Max(0L, c1 - c0);
            phaseAllAlloc[3] += Math.Max(0L, a1 - a0);

            // 4: SleepBodies (serial loop)
            c0 = GC.GetAllocatedBytesForCurrentThread();
            a0 = GC.GetTotalAllocatedBytes(true);
            t0 = Stopwatch.GetTimestamp();
            for (var i = 0; i < span.Length; i++)
            {
                _solve.SleepBodies(in span[i], sleepStatus);
            }
            t1 = Stopwatch.GetTimestamp();
            a1 = GC.GetTotalAllocatedBytes(true);
            c1 = GC.GetAllocatedBytesForCurrentThread();
            phaseTimes[4] += TicksToUs(t1 - t0);
            phaseCurAlloc[4] += Math.Max(0L, c1 - c0);
            phaseAllAlloc[4] += Math.Max(0L, a1 - a0);

            if (captureIslands)
                _islandStats = CaptureIslandStats(span);

            // 5: Return+Cleanup (ReturnIsland, Cleanup, auto ClearForces, _invDt0 update)
            c0 = GC.GetAllocatedBytesForCurrentThread();
            a0 = GC.GetTotalAllocatedBytes(true);
            t0 = Stopwatch.GetTimestamp();
            for (var i = 0; i < span.Length; i++)
            {
                _solve.ReturnIsland(in span[i]);
            }
            _solve.Cleanup(frameTime);
            if (_solve.GetAutoClearForces(_physics))
                _solve.ClearForces();
            _solve.SetInvDt0(_physics, invDt);
            t1 = Stopwatch.GetTimestamp();
            a1 = GC.GetTotalAllocatedBytes(true);
            c1 = GC.GetAllocatedBytesForCurrentThread();
            phaseTimes[5] += TicksToUs(t1 - t0);
            phaseCurAlloc[5] += Math.Max(0L, c1 - c0);
            phaseAllAlloc[5] += Math.Max(0L, a1 - a0);
        }

        private double RunEngineManualTickTimedStep(float dt, int substeps, out long alloc)
        {
            var frameTime = dt / substeps;
            var effectiveCurTime = _timing.CurTime;
            _physics.EffectiveCurTime = effectiveCurTime;
            var tickUs = 0.0;
            var tickAlloc = 0L;
            for (var s = 0; s < substeps; s++)
            {
                var updateBefore = new PhysicsUpdateBeforeSolveEvent(false, frameTime);
                _harness.RaiseBefore(ref updateBefore);
                _harness.FindNewContacts();
                _harness.CollideContacts();
                var a0 = GC.GetAllocatedBytesForCurrentThread();
                var t0 = Stopwatch.GetTimestamp();
                _harness.Step(frameTime, false);
                var t1 = Stopwatch.GetTimestamp();
                var a1 = GC.GetAllocatedBytesForCurrentThread();
                tickUs += TicksToUs(t1 - t0);
                tickAlloc += Math.Max(0L, a1 - a0);
                var updateAfter = new PhysicsUpdateAfterSolveEvent(false, frameTime);
                _harness.RaiseAfter(ref updateAfter);
                effectiveCurTime += TimeSpan.FromSeconds(frameTime);
                _physics.EffectiveCurTime = effectiveCurTime;
            }
            _physics.EffectiveCurTime = null;
            alloc = tickAlloc;
            return tickUs;
        }

        private double RunEngineManualTickTimedBroadphase(float dt, int substeps, out long alloc)
        {
            var frameTime = dt / substeps;
            var effectiveCurTime = _timing.CurTime;
            _physics.EffectiveCurTime = effectiveCurTime;
            var tickUs = 0.0;
            var tickAlloc = 0L;
            for (var s = 0; s < substeps; s++)
            {
                var updateBefore = new PhysicsUpdateBeforeSolveEvent(false, frameTime);
                _harness.RaiseBefore(ref updateBefore);
                var a0 = GC.GetAllocatedBytesForCurrentThread();
                var t0 = Stopwatch.GetTimestamp();
                _harness.FindNewContacts();
                var t1 = Stopwatch.GetTimestamp();
                var a1 = GC.GetAllocatedBytesForCurrentThread();
                tickUs += TicksToUs(t1 - t0);
                tickAlloc += Math.Max(0L, a1 - a0);
                _harness.CollideContacts();
                _harness.Step(frameTime, false);
                var updateAfter = new PhysicsUpdateAfterSolveEvent(false, frameTime);
                _harness.RaiseAfter(ref updateAfter);
                effectiveCurTime += TimeSpan.FromSeconds(frameTime);
                _physics.EffectiveCurTime = effectiveCurTime;
            }
            _physics.EffectiveCurTime = null;
            alloc = tickAlloc;
            return tickUs;
        }

        private long RunSplitBroadphaseManualTick(
            float dt,
            int substeps,
            double[] tickTimes,
            long[] tickCur,
            long[] tickAll)
        {
            var frameTime = dt / substeps;
            var effectiveCurTime = _timing.CurTime;
            _physics.EffectiveCurTime = effectiveCurTime;
            var pairs = 0L;
            for (var s = 0; s < substeps; s++)
            {
                var updateBefore = new PhysicsUpdateBeforeSolveEvent(false, frameTime);
                _harness.RaiseBefore(ref updateBefore);
                pairs += RunSplitBroadphaseStep(frameTime, tickTimes, tickCur, tickAll);
                _harness.CollideContacts();
                _harness.Step(frameTime, false);
                var updateAfter = new PhysicsUpdateAfterSolveEvent(false, frameTime);
                _harness.RaiseAfter(ref updateAfter);
                effectiveCurTime += TimeSpan.FromSeconds(frameTime);
                _physics.EffectiveCurTime = effectiveCurTime;
            }
            _physics.EffectiveCurTime = null;
            return pairs;
        }

        private int RunSplitBroadphaseStep(
            float frameTime,
            double[] phaseTimes,
            long[] phaseCurAlloc,
            long[] phaseAllAlloc)
        {
            // 0: GridAndCopy: frame time, Pairs/matrix clear, grid contacts, MoveBuffer copy + matrix snapshot.
            var c0 = GC.GetAllocatedBytesForCurrentThread();
            var a0 = GC.GetTotalAllocatedBytes(true);
            var t0 = Stopwatch.GetTimestamp();
            var bpFrameTime = _bp.GetBroadphaseFrameTime(_bp.Broadphase);
            _bp.SetContactJobFrameTime(_bp.ContactJob, bpFrameTime);
            _bp.ClearPairs();

            var worldMatrices = _bp.GetBroadphaseWorldMatrices(_bp.ContactJob);
            var invWorldMatrices = _bp.GetBroadphaseInvWorldMatrices(_bp.ContactJob);
            worldMatrices.Clear();
            invWorldMatrices.Clear();
            _bp.PrepareMapIds.Clear();

            var moveBuffer = _physics.MoveBuffer;
            var movedGrids = _physics.MovedGrids;
            _bp.FindGridContacts(movedGrids);
            _bp.HandleGridCollisions(movedGrids);

            var activeCount = 0;
            if (moveBuffer.Count != 0)
            {
                _bp.JobMoveBuffer.Clear();
                // Pirate: match the engine's transform reuse and consecutive map lookup shortcut.
                var lastMapUid = EntityUid.Invalid;
                foreach (var proxy in moveBuffer)
                {
                    _bp.JobMoveBuffer.Add(proxy);
                    var proxyXform = proxy.Xform;
                    if (proxyXform.MapID != MapId.Nullspace)
                        _bp.PrepareMapIds.Add(proxyXform.MapID);
                    if (proxyXform.Broadphase is { } proxyBroadphase &&
                        !worldMatrices.ContainsKey(proxyBroadphase.Uid))
                    {
                        worldMatrices[proxyBroadphase.Uid] = _bp.Transform.GetWorldMatrix(proxyBroadphase.Uid);
                        invWorldMatrices[proxyBroadphase.Uid] = _bp.Transform.GetInvWorldMatrix(proxyBroadphase.Uid);
                    }

                    if (proxyXform.MapUid is { } mapUid && mapUid != lastMapUid &&
                        _bp.BroadphaseQuery.HasComponent(mapUid))
                    {
                        lastMapUid = mapUid;
                        if (worldMatrices.ContainsKey(mapUid))
                            continue;
                        worldMatrices[mapUid] = _bp.Transform.GetWorldMatrix(mapUid);
                        invWorldMatrices[mapUid] = _bp.Transform.GetInvWorldMatrix(mapUid);
                    }
                }
                activeCount = moveBuffer.Count;
            }
            var t1 = Stopwatch.GetTimestamp();
            var a1 = GC.GetTotalAllocatedBytes(true);
            var c1 = GC.GetAllocatedBytesForCurrentThread();
            phaseTimes[0] += TicksToUs(t1 - t0);
            phaseCurAlloc[0] += Math.Max(0L, c1 - c0);
            phaseAllAlloc[0] += Math.Max(0L, a1 - a0);

            if (activeCount == 0)
                return 0;

            // 1: ParallelQuery (single-pass contact job with prepared static trees when enabled)
            var nativeBroadphase = _broadphase.NativeBroadphase;
            var nativeBatch = nativeBroadphase != null && nativeBroadphase.StaticBatchEnabled;

            c0 = GC.GetAllocatedBytesForCurrentThread();
            a0 = GC.GetTotalAllocatedBytes(true);
            t0 = Stopwatch.GetTimestamp();
            if (nativeBatch)
            {
                foreach (var bpUid in worldMatrices.Keys)
                {
                    if (_bp.BroadphaseQuery.TryComp(bpUid, out var bpComp) && bpComp.StaticTree.Count > 0)
                        nativeBroadphase!.PrepareStaticTree(bpComp.StaticTree.Tree);
                }

                foreach (var mapId in _bp.PrepareMapIds)
                {
                    foreach (var grid in _bp.MapSystem.GetAllGrids(mapId))
                    {
                        if (_bp.BroadphaseQuery.TryComp(grid.Owner, out var gridBp) && gridBp.StaticTree.Count > 0)
                            nativeBroadphase!.PrepareStaticTree(gridBp.StaticTree.Tree);
                    }
                }
            }
            RunSplitJob(_bp.ContactJobInterface, activeCount);
            t1 = Stopwatch.GetTimestamp();
            a1 = GC.GetTotalAllocatedBytes(true);
            c1 = GC.GetAllocatedBytesForCurrentThread();
            phaseTimes[1] += TicksToUs(t1 - t0);
            phaseCurAlloc[1] += Math.Max(0L, c1 - c0);
            phaseAllAlloc[1] += Math.Max(0L, a1 - a0);

            var pairCount = _bp.GetPairsCount(_bp.PairsList);

            // 2: AddPairs + buffer clears
            c0 = GC.GetAllocatedBytesForCurrentThread();
            a0 = GC.GetTotalAllocatedBytes(true);
            t0 = Stopwatch.GetTimestamp();
            _bp.ProcessPairs(_physics, _bp.PairsList);
            moveBuffer.Clear();
            movedGrids.Clear();
            t1 = Stopwatch.GetTimestamp();
            a1 = GC.GetTotalAllocatedBytes(true);
            c1 = GC.GetAllocatedBytesForCurrentThread();
            phaseTimes[2] += TicksToUs(t1 - t0);
            phaseCurAlloc[2] += Math.Max(0L, c1 - c0);
            phaseAllAlloc[2] += Math.Max(0L, a1 - a0);

            return pairCount;
        }

        private static void PrintSubPhaseHeader(string percentLabel)
        {
            Console.WriteLine($"{"Subphase",-24} | {"mean us",9} | {"p50 us",9} | {"p95 us",9} | {"p99 us",9} | {"max us",9} | {percentLabel,12} | {"curThread B/t",14} | {"allThreads B/t",14}");
            Console.WriteLine(new string('-', 130));
        }

        private static void PrintSubPhaseRow(SubPhaseStats stats, double totalMean, string percentLabel)
        {
            var percent = totalMean > 0.0 ? stats.Mean / totalMean * 100.0 : 0.0;
            Console.WriteLine($"{stats.Name,-24} | {stats.Mean,9:F1} | {stats.P50,9:F1} | {stats.P95,9:F1} | {stats.P99,9:F1} | {stats.Max,9:F1} | {percent,11:F1}% | {stats.CurAllocPerTick,14:F0} | {stats.AllAllocPerTick,14:F0}");
        }

        private static void PrintScalingTable(
            string title,
            string fromLabel,
            string toLabel,
            string[] names,
            SubPhaseStats[] from,
            SubPhaseStats[] to)
        {
            Console.WriteLine($"=== {title} ===");
            Console.WriteLine($"{fromLabel} -> {toLabel}");
            Console.WriteLine($"{"Subphase",-24} | {fromLabel + " mean",14} | {toLabel + " mean",14} | {"mean spd",8} | {"reduction",9} | {fromLabel + " p50",12} | {toLabel + " p50",12} | {"p50 spd",8}");
            Console.WriteLine(new string('-', 118));
            for (var i = 0; i < names.Length; i++)
            {
                var a = from[i];
                var b = to[i];
                var speedup = b.Mean > 0 ? a.Mean / b.Mean : 0.0;
                var reduction = a.Mean > 0 ? (1.0 - b.Mean / a.Mean) * 100.0 : 0.0;
                var p50Speedup = b.P50 > 0 ? a.P50 / b.P50 : 0.0;
                Console.WriteLine($"{names[i],-24} | {a.Mean,14:F1} | {b.Mean,14:F1} | {speedup,7:F2}x | {reduction,8:F1}% | {a.P50,12:F1} | {b.P50,12:F1} | {p50Speedup,7:F2}x");
            }
            Console.WriteLine();
        }

        private static IslandStatsSnapshot CaptureIslandStats(ReadOnlySpan<SharedPhysicsSystem.IslandData> islands)
        {
            var count = islands.Length;
            var stats = new IslandStatsSnapshot { IslandCount = count };
            if (count == 0)
            {
                stats.Top = Array.Empty<TopIslandEntry>();
                return stats;
            }

            var bodyCounts = new int[count];
            var contactCounts = new int[count];
            var jointCounts = new int[count];
            for (var i = 0; i < count; i++)
            {
                var island = islands[i];
                var b = island.Bodies.Count;
                var c = island.Contacts.Count;
                var j = island.Joints.Count;
                bodyCounts[i] = b;
                contactCounts[i] = c;
                jointCounts[i] = j;
                stats.TotalBodies += b;
                stats.TotalContacts += c;
                stats.TotalJoints += j;
                if (island.LoneIsland) stats.LoneIslands++;
                if (island.PositionSolved) stats.SolvedIslands++;
                if (b == 1) stats.Bucket1++;
                else if (b <= 4) stats.Bucket2To4++;
                else if (b <= 8) stats.Bucket5To8++;
                else if (b <= 16) stats.Bucket9To16++;
                else if (b <= 32) stats.Bucket17To32++;
                else stats.Bucket33Plus++;
            }

            var sortedBodies = (int[]) bodyCounts.Clone();
            Array.Sort(sortedBodies);
            var sortedContacts = (int[]) contactCounts.Clone();
            Array.Sort(sortedContacts);
            var bodyDoubles = new double[count];
            var contactDoubles = new double[count];
            for (var i = 0; i < count; i++)
            {
                bodyDoubles[i] = sortedBodies[i];
                contactDoubles[i] = sortedContacts[i];
            }
            stats.BodyMin = bodyDoubles[0];
            stats.BodyAvg = bodyDoubles.Average();
            stats.BodyP50 = Percentile(bodyDoubles, 0.50);
            stats.BodyP95 = Percentile(bodyDoubles, 0.95);
            stats.BodyMax = bodyDoubles[^1];
            stats.ContactMin = contactDoubles[0];
            stats.ContactAvg = contactDoubles.Average();
            stats.ContactP50 = Percentile(contactDoubles, 0.50);
            stats.ContactP95 = Percentile(contactDoubles, 0.95);
            stats.ContactMax = contactDoubles[^1];

            var topCount = Math.Min(5, count);
            var topIndices = new int[topCount];
            for (var i = 0; i < topCount; i++)
                topIndices[i] = -1;
            for (var i = 0; i < count; i++)
            {
                for (var rank = 0; rank < topCount; rank++)
                {
                    var other = topIndices[rank];
                    var better = other < 0
                                 || bodyCounts[i] > bodyCounts[other]
                                 || (bodyCounts[i] == bodyCounts[other] && contactCounts[i] > contactCounts[other])
                                 || (bodyCounts[i] == bodyCounts[other] && contactCounts[i] == contactCounts[other] && i < other);
                    if (!better)
                        continue;
                    for (var k = topCount - 1; k > rank; k--)
                        topIndices[k] = topIndices[k - 1];
                    topIndices[rank] = i;
                    break;
                }
            }
            var top = new TopIslandEntry[topCount];
            for (var rank = 0; rank < topCount; rank++)
            {
                var idx = topIndices[rank];
                var island = islands[idx];
                top[rank] = new TopIslandEntry(
                    rank + 1,
                    island.Index,
                    bodyCounts[idx],
                    contactCounts[idx],
                    jointCounts[idx],
                    island.LoneIsland,
                    island.PositionSolved,
                    island.Offset);
            }
            stats.Top = top;
            return stats;
        }

        private static void PrintIslandStats(IslandStatsSnapshot s)
        {
            Console.WriteLine($"Island stats (measure tick 0, substep 0 after SleepBodies, before ReturnIsland): islands={s.IslandCount}, totalIslandBodies={s.TotalBodies}, totalIslandContacts={s.TotalContacts}, totalIslandJoints={s.TotalJoints}, loneIslands={s.LoneIslands}, solvedIslands={s.SolvedIslands}");
            Console.WriteLine($"  bodies/island min/avg/p50/p95/max={s.BodyMin:F1}/{s.BodyAvg:F1}/{s.BodyP50:F1}/{s.BodyP95:F1}/{s.BodyMax:F1}; contacts/island min/avg/p50/p95/max={s.ContactMin:F1}/{s.ContactAvg:F1}/{s.ContactP50:F1}/{s.ContactP95:F1}/{s.ContactMax:F1}");
            Console.WriteLine($"  bodyCount buckets: 1={s.Bucket1}, 2-4={s.Bucket2To4}, 5-8={s.Bucket5To8}, 9-16={s.Bucket9To16}, 17-32={s.Bucket17To32}, 33+={s.Bucket33Plus}");
            for (var i = 0; i < s.Top.Length; i++)
            {
                var t = s.Top[i];
                Console.WriteLine($"  top{i + 1}: islandIndex={t.Index} bodies={t.Bodies} contacts={t.Contacts} joints={t.Joints} lone={t.Lone} solved={t.Solved} offset={t.Offset}");
            }
        }

        private void RunStateParityForCurrentConfig(int threads, float frameTime)
        {
            ResetScene(_trackedBodies, _xformSys, _physics);
            _harness.FindNewContacts();
            _harness.CollideContacts();

            var entries = new List<PhysicsEntityEntry>();
            var query = _entMan.EntityQueryEnumerator<PhysicsComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out var body, out var xform))
            {
                _setSleepTime(body, 0f);
                entries.Add(new PhysicsEntityEntry(uid, body, xform));
            }

            PrepareTick(_trackedBodies, _physics, _xformSys, 0);

            var baseBody = CaptureBodyState(entries);
            var baseContacts = CaptureContactState();
            var baseInvDt0 = _solve.GetInvDt0(_physics);

            var scratchTimes = new double[6];
            var scratchCur = new long[6];
            var scratchAll = new long[6];

            RunSplitStep(frameTime, false, scratchTimes, scratchCur, scratchAll, captureIslands: false);
            var splitBody = CaptureBodyState(entries);
            var splitContacts = CaptureContactState();
            var splitInvDt0 = _solve.GetInvDt0(_physics);

            RestoreBodyState(entries, baseBody);
            RestoreContactState(baseContacts);
            _solve.SetInvDt0(_physics, baseInvDt0);

            _harness.Step(frameTime, false);
            var engineBody = CaptureBodyState(entries);
            var engineContacts = CaptureContactState();
            var engineInvDt0 = _solve.GetInvDt0(_physics);

            var parity = CompareStates(entries, splitBody, splitContacts, engineBody, engineContacts);
            var status = parity.OverTolerance == 0 && parity.ContactMismatches == 0 && parity.FlagMismatches == 0 ? "PASS" : "FAIL";
            Console.WriteLine($"State parity ({status}) split Step vs engine Step | threads={threads}, 1 substep frameTime={frameTime:F4}s, bodies={entries.Count}, contacts={splitContacts.Contacts.Length}, invDt0 split={splitInvDt0:F4}/engine={engineInvDt0:F4}");
            Console.WriteLine($"  max |dLocalPos|={parity.MaxLocalPos:E2}, |dLocalRot|={parity.MaxLocalRot:E2}, |dLinVel|={parity.MaxLinVel:E2}, |dAngVel|={parity.MaxAngVel:E2}, |dSleepTime|={parity.MaxSleepTime:E2}, |dForce|={parity.MaxForce:E2}, |dTorque|={parity.MaxTorque:E2}, |dManifold|={parity.MaxManifold:E2}, |dImpulse|={parity.MaxImpulse:E2}; mismatches(over tol {StateParityTolerance:E0})={parity.OverTolerance}, contactMismatches={parity.ContactMismatches}, flagMismatches={parity.FlagMismatches}, awakeMismatches={parity.AwakeMismatches}");
            if (parity.OverTolerance > 0 || parity.ContactMismatches > 0)
                Console.WriteLine($"  firstMismatch: {parity.FirstMismatch}");
            Console.WriteLine();
        }

        private BodyStateSnapshot CaptureBodyState(List<PhysicsEntityEntry> entries)
        {
            var n = entries.Count;
            var s = new BodyStateSnapshot
            {
                LocalPositions = new Vector2[n],
                LocalRotations = new double[n],
                LinearVelocities = new Vector2[n],
                AngularVelocities = new float[n],
                Awake = new bool[n],
                SleepTimes = new float[n],
                Forces = new Vector2[n],
                Torques = new float[n],
                CanCollide = new bool[n],
                Island = new bool[n],
                InvDt0 = _solve.GetInvDt0(_physics),
            };
            for (var i = 0; i < n; i++)
            {
                var e = entries[i];
                s.LocalPositions[i] = e.Xform._localPosition;
                s.LocalRotations[i] = e.Xform._localRotation.Theta;
                s.LinearVelocities[i] = e.Body.LinearVelocity;
                s.AngularVelocities[i] = e.Body.AngularVelocity;
                s.Awake[i] = e.Body.Awake;
                s.SleepTimes[i] = e.Body.SleepTime;
                s.Forces[i] = e.Body.Force;
                s.Torques[i] = e.Body.Torque;
                s.CanCollide[i] = e.Body.CanCollide;
                s.Island[i] = e.Body.Island;
            }
            s.AwakeBodiesOrder.AddRange(_physics.AwakeBodies);
            return s;
        }

        private void RestoreBodyState(List<PhysicsEntityEntry> entries, BodyStateSnapshot s)
        {
            _physics.AwakeBodies.Clear();
            for (var i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                e.Xform._localPosition = s.LocalPositions[i];
                e.Xform._localRotation = new Angle(s.LocalRotations[i]);
                e.Xform.MatricesDirty = true;
                _setLinearVelocity(e.Body, s.LinearVelocities[i]);
                _setAngularVelocity(e.Body, s.AngularVelocities[i]);
                _setAwake(e.Body, s.Awake[i]);
                _setSleepTime(e.Body, s.SleepTimes[i]);
                _setForce(e.Body, s.Forces[i]);
                _setTorque(e.Body, s.Torques[i]);
                _setCanCollide(e.Body, s.CanCollide[i]);
                _setIsland(e.Body, s.Island[i]);
                _getIslandIndex(e.Body).Clear();
            }
            foreach (var awake in s.AwakeBodiesOrder)
                _physics.AwakeBodies.Add(awake);
            _solve.SetInvDt0(_physics, s.InvDt0);
        }

        private ContactStateSnapshot CaptureContactState()
        {
            var list = _solve.ActiveContacts;
            var n = list.Count;
            var s = new ContactStateSnapshot
            {
                Contacts = new Contact[n],
                Manifolds = new Manifold[n],
                Flags = new ContactFlags[n],
                Enabled = new bool[n],
                IsTouching = new bool[n],
            };
            var node = list.First;
            var i = 0;
            while (node != null)
            {
                var c = node.Value;
                s.Contacts[i] = c;
                s.Manifolds[i] = c.Manifold;
                s.Flags[i] = c.Flags;
                s.Enabled[i] = c.Enabled;
                s.IsTouching[i] = c.IsTouching;
                node = node.Next;
                i++;
            }
            if (i != n)
                throw new InvalidOperationException($"Contact list count mismatch: {i} != {n}");
            return s;
        }

        private void RestoreContactState(ContactStateSnapshot s)
        {
            var list = _solve.ActiveContacts;
            if (list.Count != s.Contacts.Length)
                throw new InvalidOperationException($"Contact list size changed during parity test: {list.Count} != {s.Contacts.Length}");
            var node = list.First;
            var i = 0;
            while (node != null)
            {
                var c = node.Value;
                if (!ReferenceEquals(c, s.Contacts[i]))
                    throw new InvalidOperationException("Contact list order changed during parity test");
                c.Manifold = s.Manifolds[i];
                c.Flags = s.Flags[i];
                c.Enabled = s.Enabled[i];
                c.IsTouching = s.IsTouching[i];
                node = node.Next;
                i++;
            }
        }

        private sealed class ParityDiff
        {
            public double MaxLocalPos;
            public double MaxLocalRot;
            public double MaxLinVel;
            public double MaxAngVel;
            public double MaxSleepTime;
            public double MaxForce;
            public double MaxTorque;
            public double MaxManifold;
            public double MaxImpulse;
            public int OverTolerance;
            public int ContactMismatches;
            public int FlagMismatches;
            public int AwakeMismatches;
            public string FirstMismatch = string.Empty;
        }

        private static double AbsDiff(float a, float b) => Math.Abs((double) a - b);
        private static double AngleDiff(double a, double b)
        {
            var d = a - b;
            while (d > Math.PI) d -= Math.Tau;
            while (d < -Math.PI) d += Math.Tau;
            return Math.Abs(d);
        }

        private static ParityDiff CompareStates(
            List<PhysicsEntityEntry> entries,
            BodyStateSnapshot splitBody,
            ContactStateSnapshot splitContacts,
            BodyStateSnapshot engineBody,
            ContactStateSnapshot engineContacts)
        {
            var d = new ParityDiff();
            for (var i = 0; i < entries.Count; i++)
            {
                var pos = Vector2.Distance(splitBody.LocalPositions[i], engineBody.LocalPositions[i]);
                var rot = AngleDiff(splitBody.LocalRotations[i], engineBody.LocalRotations[i]);
                var lin = Vector2.Distance(splitBody.LinearVelocities[i], engineBody.LinearVelocities[i]);
                var ang = AbsDiff(splitBody.AngularVelocities[i], engineBody.AngularVelocities[i]);
                var sleep = AbsDiff(splitBody.SleepTimes[i], engineBody.SleepTimes[i]);
                var force = Vector2.Distance(splitBody.Forces[i], engineBody.Forces[i]);
                var torque = AbsDiff(splitBody.Torques[i], engineBody.Torques[i]);
                d.MaxLocalPos = Math.Max(d.MaxLocalPos, pos);
                d.MaxLocalRot = Math.Max(d.MaxLocalRot, rot);
                d.MaxLinVel = Math.Max(d.MaxLinVel, lin);
                d.MaxAngVel = Math.Max(d.MaxAngVel, ang);
                d.MaxSleepTime = Math.Max(d.MaxSleepTime, sleep);
                d.MaxForce = Math.Max(d.MaxForce, force);
                d.MaxTorque = Math.Max(d.MaxTorque, torque);
                if (splitBody.Awake[i] != engineBody.Awake[i]) d.AwakeMismatches++;
                if (splitBody.CanCollide[i] != engineBody.CanCollide[i] || splitBody.Island[i] != engineBody.Island[i])
                    d.OverTolerance++;
                if (pos > StateParityTolerance || rot > StateParityTolerance || lin > StateParityTolerance ||
                    ang > StateParityTolerance || sleep > StateParityTolerance || force > StateParityTolerance ||
                    torque > StateParityTolerance)
                {
                    if (d.OverTolerance == 0)
                    {
                        var e = entries[i];
                        d.FirstMismatch = $"body uid={e.Uid.Id} pos={pos:E2} rot={rot:E2} linVel={lin:E2} angVel={ang:E2} sleep={sleep:E2} force={force:E2} torque={torque:E2} awake={splitBody.Awake[i]}/{engineBody.Awake[i]}";
                    }
                    d.OverTolerance++;
                }
            }

            var cCount = splitContacts.Contacts.Length;
            if (cCount != engineContacts.Contacts.Length)
                d.ContactMismatches += Math.Abs(cCount - engineContacts.Contacts.Length);
            var maxC = Math.Min(cCount, engineContacts.Contacts.Length);
            for (var i = 0; i < maxC; i++)
            {
                if (!ReferenceEquals(splitContacts.Contacts[i], engineContacts.Contacts[i]))
                    d.ContactMismatches++;
                var a = splitContacts.Manifolds[i];
                var b = engineContacts.Manifolds[i];
                var md = Math.Max(
                    Math.Max((double) Vector2.Distance(a.LocalNormal, b.LocalNormal), (double) Vector2.Distance(a.LocalPoint, b.LocalPoint)),
                    (double) Math.Abs(a.PointCount - b.PointCount));
                if (a.Type != b.Type) md = Math.Max(md, 1.0);
                var impulseDelta = 0.0;
                var pa = a.Points.AsSpan;
                var pb = b.Points.AsSpan;
                var pc = Math.Min(a.PointCount, b.PointCount);
                for (var p = 0; p < pc; p++)
                {
                    var qa = pa[p];
                    var qb = pb[p];
                    impulseDelta = Math.Max(impulseDelta, AbsDiff(qa.NormalImpulse, qb.NormalImpulse));
                    impulseDelta = Math.Max(impulseDelta, AbsDiff(qa.TangentImpulse, qb.TangentImpulse));
                    md = Math.Max(md, Vector2.Distance(qa.LocalPoint, qb.LocalPoint));
                }
                d.MaxManifold = Math.Max(d.MaxManifold, md);
                d.MaxImpulse = Math.Max(d.MaxImpulse, impulseDelta);
                if (splitContacts.Enabled[i] != engineContacts.Enabled[i] || splitContacts.IsTouching[i] != engineContacts.IsTouching[i])
                    d.ContactMismatches++;
                if (splitContacts.Flags[i] != engineContacts.Flags[i])
                    d.FlagMismatches++;
                if (md > StateParityTolerance || impulseDelta > StateParityTolerance)
                {
                    if (d.OverTolerance == 0)
                        d.FirstMismatch = $"contact[{i}] manifold={md:E2} impulse={impulseDelta:E2} flags={splitContacts.Flags[i]}/{engineContacts.Flags[i]}";
                    d.OverTolerance++;
                }
            }
            return d;
        }

        private static readonly QueryVariant[] EdibleVariants =
        {
            new("Type typeof(EdibleComponent) | DefaultFlags(110)", true, EntityLookupSystem.DefaultFlags),
            new("Generic<EdibleComponent> | DefaultFlags(110)", false, EntityLookupSystem.DefaultFlags),
            new("Type typeof(EdibleComponent) | Uncontained(78)", true, LookupFlags.Uncontained),
            new("Generic<EdibleComponent> | Uncontained(78)", false, LookupFlags.Uncontained),
            new("Type typeof(EdibleComponent) | Dynamic|Sundries|Approx(11)", true, LookupFlags.Dynamic | LookupFlags.Sundries | LookupFlags.Approximate),
            new("Generic<EdibleComponent> | Dynamic|Sundries|Approx(11)", false, LookupFlags.Dynamic | LookupFlags.Sundries | LookupFlags.Approximate),
        };

        private readonly record struct QueryVariant(string Label, bool UseTypeOverload, LookupFlags Flags);

        private static string DescribeLookupFlags(LookupFlags flags)
        {
            var parts = new List<string>(6)
            {
                $"Approximate={((flags & LookupFlags.Approximate) != 0 ? 1 : 0)}",
                $"Dynamic={((flags & LookupFlags.Dynamic) != 0 ? 1 : 0)}",
                $"Static={((flags & LookupFlags.Static) != 0 ? 1 : 0)}",
                $"Sundries={((flags & LookupFlags.Sundries) != 0 ? 1 : 0)}",
                $"Contained={((flags & LookupFlags.Contained) != 0 ? 1 : 0)}",
                $"Sensors={((flags & LookupFlags.Sensors) != 0 ? 1 : 0)}",
            };
            return $"{(int) flags} [{string.Join(", ", parts)}]";
        }

        private void RunPartC()
        {
            var lookup = _entMan.System<EntityLookupSystem>();
            var defaultFlags = EntityLookupSystem.DefaultFlags;
            var uncontained = LookupFlags.Uncontained;
            var dynamicSundriesApprox = LookupFlags.Dynamic | LookupFlags.Sundries | LookupFlags.Approximate;

            Console.WriteLine(new string('=', 118));
            Console.WriteLine($"Part C — EntityLookup EdibleComponent query diagnostic matrix (warmup={PartCWarmupTicks}, iters={PartCIters}, queries/tick={PartCQueriesPerTick}, range={PartCRange:F1}, area={PartCArea:F1})");
            Console.WriteLine($"Component counts: Count<NpcFactionMemberComponent>()={_entMan.Count<NpcFactionMemberComponent>()}, Count<EdibleComponent>()={_entMan.Count<EdibleComponent>()}, Count(typeof(EdibleComponent))={_entMan.Count(typeof(EdibleComponent))}");
            Console.WriteLine($"LookupFlags.DefaultFlags = {(int) defaultFlags} ({defaultFlags}); breakdown: {DescribeLookupFlags(defaultFlags)}");
            Console.WriteLine($"LookupFlags.Uncontained = {(int) uncontained} ({uncontained}); breakdown: {DescribeLookupFlags(uncontained)}");
            Console.WriteLine($"Variants flags Dynamic|Sundries|Approximate = {(int) dynamicSundriesApprox}; breakdown: {DescribeLookupFlags(dynamicSundriesApprox)}");
            Console.WriteLine($"area={PartCArea:F1} (UseBoundsQuery threshold area = {PartCArea:F1}; range={PartCRange:F1} circle world AABB = {(2 * PartCRange):F1}x{(2 * PartCRange):F1})");
            Console.WriteLine();

            // Exact UID parity for the three matching flag pairs.
            var parityFlagSets = new[]
            {
                ("DefaultFlags", defaultFlags),
                ("Uncontained", uncontained),
                ("Dynamic|Sundries|Approx", dynamicSundriesApprox),
            };
            var parityPairsMatched = 0;
            Console.WriteLine("UID parity check (Type overload vs Generic<EdibleComponent>, exact returned UID sets, all 30 edibleCoords per pair):");
            var typeSet = new HashSet<Entity<IComponent>>();
            var genericSet = new HashSet<Entity<EdibleComponent>>();
            var typeUids = new HashSet<EntityUid>();
            var genericUids = new HashSet<EntityUid>();
            for (var p = 0; p < parityFlagSets.Length; p++)
            {
                var (flagName, flags) = parityFlagSets[p];
                long hits = 0;
                var mismatches = 0;
                for (var i = 0; i < PartCQueriesPerTick; i++)
                {
                    typeSet.Clear();
                    lookup.GetEntitiesInRange(typeof(EdibleComponent), _edibleCoords[i], PartCRange, typeSet, flags);
                    genericSet.Clear();
                    lookup.GetEntitiesInRange<EdibleComponent>(_edibleCoords[i], PartCRange, genericSet, flags);
                    typeUids.Clear();
                    foreach (var e in typeSet)
                        typeUids.Add(e.Owner);
                    genericUids.Clear();
                    foreach (var e in genericSet)
                        genericUids.Add(e.Owner);
                    hits += genericSet.Count;
                    if (typeUids.Count != genericUids.Count || !typeUids.SetEquals(genericUids))
                        mismatches++;
                }
                var ok = mismatches == 0;
                if (ok) parityPairsMatched++;
                Console.WriteLine($"  {flagName,-24} flags={(int) flags,3}: {(ok ? "MATCH" : "MISMATCH")} queries={PartCQueriesPerTick}, hits/query avg={(double) hits / PartCQueriesPerTick:F2}, mismatchedQueries={mismatches}");
            }
            Console.WriteLine($"  UID parity summary: {parityPairsMatched}/{parityFlagSets.Length} matching flag pairs exact UID match");
            Console.WriteLine();

            // Warmup all six variants.
            for (var w = 0; w < PartCWarmupTicks; w++)
            {
                for (var v = 0; v < EdibleVariants.Length; v++)
                {
                    RunEdibleQueryBatch(lookup, EdibleVariants[v], _edibleCoords, typeSet, genericSet, out _);
                }
            }

            var samples = new double[EdibleVariants.Length][];
            for (var v = 0; v < EdibleVariants.Length; v++)
                samples[v] = new double[PartCIters];
            var allocTotals = new long[EdibleVariants.Length];
            var hitTotals = new long[EdibleVariants.Length];

            for (var t = 0; t < PartCIters; t++)
            {
                for (var v = 0; v < EdibleVariants.Length; v++)
                {
                    var a0 = GC.GetAllocatedBytesForCurrentThread();
                    var t0 = Stopwatch.GetTimestamp();
                    RunEdibleQueryBatch(lookup, EdibleVariants[v], _edibleCoords, typeSet, genericSet, out var hits);
                    var t1 = Stopwatch.GetTimestamp();
                    var a1 = GC.GetAllocatedBytesForCurrentThread();
                    samples[v][t] = TicksToUs(t1 - t0);
                    allocTotals[v] += Math.Max(0L, a1 - a0);
                    hitTotals[v] += hits;
                }
            }

            var stats = new BenchStats[EdibleVariants.Length];
            for (var v = 0; v < EdibleVariants.Length; v++)
                stats[v] = new BenchStats(EdibleVariants[v].Label, samples[v], allocTotals[v]);

            var labelWidth = 0;
            foreach (var variant in EdibleVariants)
                labelWidth = Math.Max(labelWidth, variant.Label.Length);
            Console.WriteLine($"{"Variant (query batch 30q/t)".PadRight(labelWidth)} | {"mean us",9} | {"p50 us",9} | {"p95 us",9} | {"p99 us",9} | {"max us",9} | {"us/q",7} | {"hits/t",7} | {"alloc B/t",10}");
            Console.WriteLine(new string('-', labelWidth + 86));
            for (var v = 0; v < EdibleVariants.Length; v++)
            {
                var st = stats[v];
                var hitsPerTick = (double) hitTotals[v] / Math.Max(1, PartCIters);
                Console.WriteLine($"{st.Name.PadRight(labelWidth)} | {st.Mean,9:F1} | {st.P50,9:F1} | {st.P95,9:F1} | {st.P99,9:F1} | {st.Max,9:F1} | {st.Mean / PartCQueriesPerTick,7:F3} | {hitsPerTick,7:F2} | {st.AllocPerTick,10:F0}");
            }
            Console.WriteLine();
        }

        private static void RunEdibleQueryBatch(
            EntityLookupSystem lookup,
            QueryVariant variant,
            MapCoordinates[] coords,
            HashSet<Entity<IComponent>> typeSet,
            HashSet<Entity<EdibleComponent>> genericSet,
            out long hits)
        {
            hits = 0;
            if (variant.UseTypeOverload)
            {
                for (var i = 0; i < PartCQueriesPerTick; i++)
                {
                    typeSet.Clear();
                    lookup.GetEntitiesInRange(typeof(EdibleComponent), coords[i], PartCRange, typeSet, variant.Flags);
                    hits += typeSet.Count;
                }
            }
            else
            {
                for (var i = 0; i < PartCQueriesPerTick; i++)
                {
                    genericSet.Clear();
                    lookup.GetEntitiesInRange<EdibleComponent>(coords[i], PartCRange, genericSet, variant.Flags);
                    hits += genericSet.Count;
                }
            }
        }
    }

    private static SceneSnapshot CaptureSnapshot(
        IEntityManager entMan,
        SharedPhysicsSystem physicsSys,
        Func<int> getContactCount,
        ICollection<FixtureProxy> moveBuffer,
        EntityUid mainGrid)
    {
        if (!entMan.TryGetComponent<BroadphaseComponent>(mainGrid, out var bp))
            throw new InvalidOperationException($"Main grid {mainGrid} has no BroadphaseComponent");

        return new SceneSnapshot(
            entMan.Count<PhysicsComponent>(),
            physicsSys.AwakeBodies.Count,
            getContactCount(),
            moveBuffer.Count,
            bp.StaticTree.Count,
            bp.DynamicTree.Count,
            bp.SundriesTree.Count,
            bp.StaticSundriesTree.Count,
            mainGrid);
    }

    private static void PrintStatsHeader()
    {
        Console.WriteLine($"{"Phase",-28} | {"mean us",9} | {"p50 us",9} | {"p95 us",9} | {"p99 us",9} | {"max us",9} | {"% Physics",9} | {"alloc B/t",10}");
        Console.WriteLine(new string('-', 114));
    }

    private static void PrintStatsRow(BenchStats stats, double totalMean, bool showPercent = true)
    {
        var percent = showPercent && totalMean > 0.0 ? stats.Mean / totalMean * 100.0 : 100.0;
        Console.WriteLine($"{stats.Name,-28} | {stats.Mean,9:F1} | {stats.P50,9:F1} | {stats.P95,9:F1} | {stats.P99,9:F1} | {stats.Max,9:F1} | {percent,8:F1}% | {stats.AllocPerTick,10:F0}");
    }

    private static void PrintSnapshot(string label, SceneSnapshot s)
    {
        Console.WriteLine($"{label}: Total PhysicsComponent={s.TotalPhysics}, AwakeBodies={s.AwakeBodies}, ActiveContacts={s.ActiveContacts}, MoveBuffer={s.MoveBufferCount}");
        Console.WriteLine($"  Broadphase({s.BroadphaseOwner}): StaticTree={s.StaticTree}, DynamicTree={s.DynamicTree}, SundriesTree={s.SundriesTree}, StaticSundriesTree={s.StaticSundriesTree}");
    }

    private static void ResetScene(List<BodyEntry> bodies, SharedTransformSystem xformSys, SharedPhysicsSystem physicsSys)
    {
        foreach (var body in bodies)
        {
            xformSys.SetLocalRotation(body.Uid, Angle.Zero);
            xformSys.SetCoordinates(body.Uid, body.InitialCoords);
            physicsSys.SetAwake((body.Uid, body.Phys), true);
            physicsSys.SetLinearVelocity(body.Uid, Vector2.Zero, dirty: false, wakeBody: false, body: body.Phys);
            physicsSys.SetAngularVelocity(body.Uid, 0f, dirty: false, body: body.Phys);
        }
    }

    private static void PrepareTick(
        List<BodyEntry> bodies,
        SharedPhysicsSystem physicsSys,
        SharedTransformSystem xformSys,
        int tick)
    {
        for (var i = 0; i < bodies.Count; i++)
        {
            var entry = bodies[i];
            var body = entry.Phys;

            if (!body.CanCollide)
                continue;

            var angle = entry.BaseAngle + tick * entry.TurnRate + MathF.Sin(tick * 0.11f + entry.Phase) * 0.45f;
            var dir = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
            var speed = entry.BaseSpeed * (0.9f + 0.1f * MathF.Sin(tick * 0.17f + entry.Phase));

            if (entry.IsCluster)
            {
                var pos = xformSys.GetMapCoordinates(entry.Uid).Position;
                var toCenter = entry.ClusterCenterWorld - pos;
                if (toCenter.LengthSquared() > 0.75f * 0.75f)
                {
                    dir = Vector2.Normalize(toCenter);
                    speed = MathF.Max(speed, 0.32f);
                }
            }

            var velocity = dir * speed;

            if (entry.IsMob)
            {
                physicsSys.SetAwake((entry.Uid, body), true);
                physicsSys.SetLinearVelocity(entry.Uid, velocity, dirty: false, wakeBody: true, body: body);
                if (entry.Mover != null)
                    entry.Mover.WishDir = dir;
            }
            else
            {
                var moving = body.Awake && body.LinearVelocity.LengthSquared() >= 0.05f * 0.05f;
                if (!moving)
                {
                    physicsSys.SetLinearVelocity(entry.Uid, velocity, dirty: false, wakeBody: true, body: body);
                }
            }
        }
    }

    private static BodyEntry MakeBodyEntry(
        IEntityManager entMan,
        EntityUid uid,
        PhysicsComponent phys,
        bool isMob,
        bool isCluster,
        Vector2 clusterCenterWorld,
        Random rng,
        bool forceMovingMob)
    {
        var xform = entMan.GetComponent<TransformComponent>(uid);
        var angle = (float) (rng.NextDouble() * Math.PI * 2.0);
        var entry = new BodyEntry
        {
            Uid = uid,
            Phys = phys,
            Mover = entMan.GetComponentOrNull<InputMoverComponent>(uid),
            InitialCoords = xform.Coordinates,
            IsMob = isMob,
            IsCluster = isCluster,
            ClusterCenterWorld = clusterCenterWorld,
            BaseAngle = angle,
            TurnRate = (float) ((rng.NextDouble() - 0.5) * 0.08),
            BaseSpeed = isMob
                ? (float) (0.65 + rng.NextDouble() * 0.55)
                : isCluster
                    ? (float) (0.16 + rng.NextDouble() * 0.12)
                    : (float) (0.20 + rng.NextDouble() * 0.22),
            Phase = (float) (rng.NextDouble() * Math.PI * 2.0),
        };

        if (isMob && entry.Mover == null)
            entry.Mover = entMan.EnsureComponent<InputMoverComponent>(uid);

        if (isMob && forceMovingMob)
        {
            entry.Mover!.WishDir = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
        }

        return entry;
    }

    private static float ScatterHash(Vector2 pos)
    {
        var x = (int) MathF.Round(pos.X * 4f);
        var y = (int) MathF.Round(pos.Y * 4f);
        var h = unchecked((uint) x * 73856093u ^ (uint) y * 19349663u);
        h ^= h >> 13;
        // Stable float in [0, 1) for sorting.
        return (h & 0x00FFFFFFu) / 16777216f;
    }

    public static async Task RunAsync(string mapArg)
    {
#if !DEBUG
        ProgramShared.PathOffset = "";
#endif
        var mapPath = ResolveMapPath(mapArg);
        var subprofileMode = Environment.GetEnvironmentVariable("PHYSICS_SUBPROFILE") == "1";
        var warmupTicks = GetEnvInt("PHYSICS_WARMUP", subprofileMode ? SubProfileDefaultWarmup : DefaultWarmupTicks);
        var measureTicks = GetEnvInt("PHYSICS_ITERS", subprofileMode ? SubProfileDefaultIters : DefaultMeasureTicks);
        var parallelOverride = GetEnvOptionalNonNegInt("PHYSICS_PARALLEL");

        var specs = new List<ConfigSpec>
        {
            new(1, "Config 1: 20 Hz (2 substeps), threads=1", 20, 1, 1f / 20f, 2),
            new(2, "Config 2: 20 Hz (2 substeps), threads=6", 20, 6, 1f / 20f, 2),
            new(3, "Config 3: 30 Hz (1 substep), threads=6", 30, 6, 1f / 30f, 1),
        };

        if (parallelOverride != null)
        {
            var requestedThreads = parallelOverride.Value == 0 ? 1 : parallelOverride.Value;
            specs = specs.Where(s => s.Threads == requestedThreads).ToList();
            if (specs.Count == 0)
            {
                specs.Add(new ConfigSpec(99, $"Config override: 20 Hz (2 substeps), threads={requestedThreads}", 20, requestedThreads, 1f / 20f, 2));
            }
        }

        PoolManager.Startup();
        try
        {
            var logOut = Environment.GetEnvironmentVariable("PHYSICS_DEBUG") != null ? Console.Out : StreamWriter.Null;
            var pair = await PoolManager.GetServerClient(
                new PoolSettings { Connected = false, Dirty = true },
                testContext: new ExternalTestContext($"PhysicsQuickBench_{mapArg}", logOut));
            try
            {
                var entMan = pair.Server.ResolveDependency<IEntityManager>();
                var timing = pair.Server.ResolveDependency<IGameTiming>();
                var parallel = pair.Server.ResolveDependency<IParallelManager>();
                var rng = pair.Server.ResolveDependency<IRobustRandom>();
                pair.Server.CfgMan.SetCVar(CVars.NetPVS, true);
                pair.Server.CfgMan.SetCVar(CVars.NetTickrate, 20);
                pair.Server.CfgMan.SetCVar(CVars.TargetMinimumTickrate, TargetMinTickrate);
                pair.Server.CfgMan.SetCVar(CVars.ThreadParallelCount, 1);
                rng.SetSeed(DefaultSeed);

                EntityUid mainGrid = default;
                var floorTiles = new List<Vector2i>();

                await pair.Server.WaitPost(() =>
                {
                    var path = new ResPath(mapPath);
                    var opts = DeserializationOptions.Default with { InitializeMaps = true };
                    if (!entMan.System<MapLoaderSystem>().TryLoadMap(path, out _, out _, opts))
                        throw new Exception($"Map load failed: {mapPath}");

                    var bestTiles = -1;
                    var gridQuery = entMan.EntityQueryEnumerator<GridAtmosphereComponent, MapGridComponent>();
                    while (gridQuery.MoveNext(out var uid, out var ga, out _))
                    {
                        if (ga.Tiles.Count > bestTiles)
                        {
                            bestTiles = ga.Tiles.Count;
                            mainGrid = uid;
                        }
                    }

                    if (mainGrid == default)
                        throw new Exception($"No main grid found in {mapPath}");

                    var mapSys = entMan.System<SharedMapSystem>();
                    var turfSys = entMan.System<TurfSystem>();
                    var gridComp = entMan.GetComponent<MapGridComponent>(mainGrid);
                    var tiles = new List<Vector2i>();
                    foreach (var tile in mapSys.GetAllTiles(mainGrid, gridComp))
                    {
                        if (tile.Tile.IsEmpty || turfSys.IsSpace(tile))
                            continue;
                        if (mapSys.GetAnchoredEntities(mainGrid, gridComp, tile.GridIndices).MoveNext(out _))
                            continue;

                        tiles.Add(tile.GridIndices);
                        if (tiles.Count >= FloorSampleCap)
                            break;
                    }

                    tiles.Sort((a, b) =>
                    {
                        var cmp = a.X.CompareTo(b.X);
                        return cmp != 0 ? cmp : a.Y.CompareTo(b.Y);
                    });

                    // Deterministic scatter order over the station.
                    tiles.Sort((a, b) =>
                    {
                        var ha = ScatterHash(new Vector2(a.X, a.Y));
                        var hb = ScatterHash(new Vector2(b.X, b.Y));
                        var cmp = ha.CompareTo(hb);
                        if (cmp != 0) return cmp;
                        cmp = a.X.CompareTo(b.X);
                        return cmp != 0 ? cmp : a.Y.CompareTo(b.Y);
                    });

                    floorTiles = tiles;
                    if (floorTiles.Count < MobCount + LooseItemCount + ClusterCount + 120)
                        throw new Exception($"Not enough free floor tiles on {mapPath}: {floorTiles.Count}");
                });

                await pair.Server.WaitRunTicks(5);

                var trackedBodies = new List<BodyEntry>(MobCount + LooseItemCount + ClusterCount * ClusterBodies);
                EntityUid[] untypedAnchors = Array.Empty<EntityUid>();
                var factionCoords = Array.Empty<MapCoordinates>();
                var edibleCoords = Array.Empty<MapCoordinates>();

                await pair.Server.WaitPost(() =>
                {
                    var mapSys = entMan.System<SharedMapSystem>();
                    var xformSys = entMan.System<SharedTransformSystem>();
                    var physicsSys = entMan.System<SharedPhysicsSystem>();
                    var gridComp = entMan.GetComponent<MapGridComponent>(mainGrid);
                    var random = new Random(DefaultSeed);

                    EntityCoordinates TileLocal(int index) =>
                        mapSys.GridTileToLocal(mainGrid, gridComp, floorTiles[index]);

                    var cursor = 0;
                    var mobsSpawnedByProto = new Dictionary<string, int>();
                    var itemsSpawnedByProto = new Dictionary<string, int>();
                    var mobsWithMover = 0;

                    // 110 moving mobs (KinematicController + InputMoverComponent + velocity).
                    for (var i = 0; i < MobCount; i++)
                    {
                        var proto = MobProtos[i % MobProtos.Length];
                        var uid = entMan.SpawnAttachedTo(proto, TileLocal(cursor++));
                        var phys = entMan.GetComponent<PhysicsComponent>(uid);
                        if (phys.BodyType != BodyType.KinematicController)
                            throw new Exception($"Mob {proto} has unexpected bodyType {phys.BodyType}");
                        if (entMan.HasComponent<InputMoverComponent>(uid))
                            mobsWithMover++;
                        var entry = MakeBodyEntry(entMan, uid, phys, isMob: true, isCluster: false,
                            clusterCenterWorld: Vector2.Zero, random, forceMovingMob: true);
                        trackedBodies.Add(entry);
                        mobsSpawnedByProto[proto] = mobsSpawnedByProto.GetValueOrDefault(proto) + 1;
                    }

                    // 160 loose dynamic items/crates/canisters.
                    for (var i = 0; i < LooseItemCount; i++)
                    {
                        var proto = LooseItemProtos[i % LooseItemProtos.Length];
                        var uid = entMan.SpawnAttachedTo(proto, TileLocal(cursor++));
                        var phys = entMan.GetComponent<PhysicsComponent>(uid);
                        if (phys.BodyType != BodyType.Dynamic)
                            throw new Exception($"Loose item {proto} has unexpected bodyType {phys.BodyType}");
                        trackedBodies.Add(MakeBodyEntry(entMan, uid, phys, isMob: false, isCluster: false,
                            clusterCenterWorld: Vector2.Zero, random, forceMovingMob: false));
                        itemsSpawnedByProto[proto] = itemsSpawnedByProto.GetValueOrDefault(proto) + 1;
                    }

                    // 24 clustered dynamic colliding bodies.
                    for (var c = 0; c < ClusterCount; c++)
                    {
                        var centerLocal = TileLocal(cursor++);
                        var centerWorld = xformSys.ToMapCoordinates(centerLocal).Position;
                        for (var j = 0; j < ClusterBodies; j++)
                        {
                            var ang = MathF.Tau * j / ClusterBodies;
                            var offset = new Vector2(MathF.Cos(ang), MathF.Sin(ang)) * 0.45f;
                            var coord = centerLocal.Offset(offset);
                            var uid = entMan.SpawnAttachedTo("FoodApple", coord);
                            var phys = entMan.GetComponent<PhysicsComponent>(uid);
                            if (phys.BodyType != BodyType.Dynamic)
                                throw new Exception($"Cluster item FoodApple has unexpected bodyType {phys.BodyType}");
                            trackedBodies.Add(MakeBodyEntry(entMan, uid, phys, isMob: false, isCluster: true,
                                clusterCenterWorld: centerWorld, random, forceMovingMob: false));
                        }
                    }

                    // Scenario B anchors and query coordinates (valid walkable tiles).
                    var mapId = entMan.GetComponent<TransformComponent>(mainGrid).MapID;
                    var anchorStart = cursor;
                    untypedAnchors = new EntityUid[UntypedQueriesPerTick];
                    for (var i = 0; i < untypedAnchors.Length; i++)
                    {
                        var coord = TileLocal((anchorStart + i) % floorTiles.Count);
                        untypedAnchors[i] = entMan.SpawnAttachedTo(null, coord);
                    }

                    var factionStart = anchorStart + UntypedQueriesPerTick;
                    factionCoords = new MapCoordinates[FactionQueriesPerTick];
                    for (var i = 0; i < factionCoords.Length; i++)
                    {
                        var coord = TileLocal((factionStart + i) % floorTiles.Count);
                        factionCoords[i] = xformSys.ToMapCoordinates(coord);
                    }

                    var edibleStart = factionStart + FactionQueriesPerTick;
                    edibleCoords = new MapCoordinates[EdibleQueriesPerTick];
                    for (var i = 0; i < edibleCoords.Length; i++)
                    {
                        var coord = TileLocal((edibleStart + i) % floorTiles.Count);
                        edibleCoords[i] = xformSys.ToMapCoordinates(coord);
                    }

                    Console.WriteLine($"=== PhysicsQuickBench ({mapArg}, map={mapPath}, warmup={warmupTicks}, iters={measureTicks}, seed={DefaultSeed}) ===");
                    Console.WriteLine($"Scene spawn: floorTiles={floorTiles.Count}, trackedActive={trackedBodies.Count} (mobs={MobCount}, looseItems={LooseItemCount}, clustered={ClusterCount * ClusterBodies})");
                    Console.WriteLine($"  Mobs: {string.Join(", ", mobsSpawnedByProto.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value}"))}; nativeInputMover={mobsWithMover}/{MobCount}");
                    Console.WriteLine($"  Loose items: {string.Join(", ", itemsSpawnedByProto.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value}"))}");
                    Console.WriteLine($"  ScenarioB: anchors={untypedAnchors.Length}, factionCoords={factionCoords.Length}, edibleCoords={edibleCoords.Length}, mainGrid={mainGrid}, mapId={mapId}");
                    Console.WriteLine();
                });

                // Let spawned entities complete init and settle once.
                await pair.Server.WaitRunTicks(10);

                await pair.Server.WaitPost(() =>
                {
                    var harness = new PhysicsHarness(entMan, timing);
                    var xformSys = entMan.System<SharedTransformSystem>();
                    var results = new List<ConfigResult>(specs.Count);

                    // Refresh component refs in case initialization replaced anything.
                    foreach (var body in trackedBodies)
                    {
                        body.Phys = entMan.GetComponent<PhysicsComponent>(body.Uid);
                        body.Mover = entMan.GetComponentOrNull<InputMoverComponent>(body.Uid);
                    }

                    // JIT/tiering pre-warm outside the reported warmup/measurement windows.
                    pair.Server.CfgMan.SetCVar(CVars.TargetMinimumTickrate, TargetMinTickrate);
                    pair.Server.CfgMan.SetCVar(CVars.NetTickrate, 20);
                    pair.Server.CfgMan.SetCVar(CVars.ThreadParallelCount, 1);
                    const int jitPrewarmTicks = 120;
                    ResetScene(trackedBodies, xformSys, harness.PhysicsSys);
                    for (var w = 0; w < jitPrewarmTicks; w++)
                    {
                        timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                        PrepareTick(trackedBodies, harness.PhysicsSys, xformSys, w);
                        var dummyMove = 0.0;
                        harness.RunManualTick(1f / 20f, 1, null, null, -1, ref dummyMove);
                    }
                    ResetScene(trackedBodies, xformSys, harness.PhysicsSys);
                    for (var w = 0; w < jitPrewarmTicks; w++)
                    {
                        timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                        PrepareTick(trackedBodies, harness.PhysicsSys, xformSys, w);
                        harness.ControlUpdate(1f / 20f);
                    }
                    ResetScene(trackedBodies, xformSys, harness.PhysicsSys);

                    if (Environment.GetEnvironmentVariable("PHYSICS_COMPARE") == "1")
                    {
                        var comparer = new PhysicsSubProfiler(
                            entMan,
                            pair.Server.CfgMan,
                            timing,
                            parallel,
                            harness,
                            xformSys,
                            trackedBodies,
                            edibleCoords,
                            warmupTicks,
                            measureTicks);
                        comparer.RunNativeCompare(untypedAnchors, factionCoords, rng);
                        return;
                    }

                    if (subprofileMode)
                    {
                        var profiler = new PhysicsSubProfiler(
                            entMan,
                            pair.Server.CfgMan,
                            timing,
                            parallel,
                            harness,
                            xformSys,
                            trackedBodies,
                            edibleCoords,
                            warmupTicks,
                            measureTicks);
                        profiler.Run();
                        return;
                    }

                    foreach (var spec in specs)
                    {
                        // Configure tickrate, substeps and parallelism.
                        pair.Server.CfgMan.SetCVar(CVars.TargetMinimumTickrate, TargetMinTickrate);
                        pair.Server.CfgMan.SetCVar(CVars.NetTickrate, spec.TickRate);
                        pair.Server.CfgMan.SetCVar(CVars.ThreadParallelCount, spec.Threads);

                        var actualSubsteps = harness.GetSubsteps();
                        var actualParallel = parallel.ParallelProcessCount;
                        var actualTickRate = timing.TickRate;
                        if (actualSubsteps != spec.ExpectedSubsteps)
                            throw new Exception($"{spec.Label}: expected _substeps={spec.ExpectedSubsteps}, got {actualSubsteps}");
                        if (actualParallel != spec.Threads)
                            throw new Exception($"{spec.Label}: expected ParallelProcessCount={spec.Threads}, got {actualParallel}");
                        if (actualTickRate != spec.TickRate)
                            throw new Exception($"{spec.Label}: expected TickRate={spec.TickRate}, got {actualTickRate}");

                        ResetScene(trackedBodies, xformSys, harness.PhysicsSys);

                        // Warmup once from the reset scene.
                        for (var w = 0; w < warmupTicks; w++)
                        {
                            timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                            PrepareTick(trackedBodies, harness.PhysicsSys, xformSys, w);
                            var dummyMove = 0.0;
                            harness.RunManualTick(spec.Dt, spec.ExpectedSubsteps, null, null, -1, ref dummyMove);
                        }

                        // Brief control check against real PhysicsSystem.Update(dt), starting from the same
                        // warm steady state as the measured phase loop below.
                        var controlSamples = new double[ControlTicks];
                        long controlAlloc = 0;
                        for (var t = 0; t < ControlTicks; t++)
                        {
                            timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                            PrepareTick(trackedBodies, harness.PhysicsSys, xformSys, warmupTicks + t);
                            var a0 = GC.GetAllocatedBytesForCurrentThread();
                            var t0 = Stopwatch.GetTimestamp();
                            harness.ControlUpdate(spec.Dt);
                            var t1 = Stopwatch.GetTimestamp();
                            var a1 = GC.GetAllocatedBytesForCurrentThread();
                            controlSamples[t] = TicksToUs(t1 - t0);
                            controlAlloc += Math.Max(0, a1 - a0);
                        }

                        var controlStats = new BenchStats("Control Update(dt)", controlSamples, controlAlloc);

                        // Re-establish the identical warm steady state before measuring the manual phases.
                        ResetScene(trackedBodies, xformSys, harness.PhysicsSys);
                        for (var w = 0; w < warmupTicks; w++)
                        {
                            timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                            PrepareTick(trackedBodies, harness.PhysicsSys, xformSys, w);
                            var dummyMove = 0.0;
                            harness.RunManualTick(spec.Dt, spec.ExpectedSubsteps, null, null, -1, ref dummyMove);
                        }

                        var snapshotBefore = CaptureSnapshot(
                            entMan, harness.PhysicsSys, harness.GetContactCount, harness.MoveBuffer, mainGrid);

                        var phaseSamples = new double[6][];
                        for (var p = 0; p < phaseSamples.Length; p++)
                            phaseSamples[p] = new double[measureTicks];
                        var allocTotals = new long[6];
                        var awakeSamples = new int[measureTicks];
                        var contactSamples = new int[measureTicks];
                        var moveBufferSum = 0.0;
                        var process = Process.GetCurrentProcess();
                        var wallStart = Stopwatch.GetTimestamp();
                        var procCpuStart = process.TotalProcessorTime;
                        var gcAllocStart = GC.GetTotalAllocatedBytes(precise: false);

                        for (var t = 0; t < measureTicks; t++)
                        {
                            timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                            PrepareTick(trackedBodies, harness.PhysicsSys, xformSys, warmupTicks + t);

                            harness.RunManualTick(spec.Dt, spec.ExpectedSubsteps, phaseSamples, allocTotals, t, ref moveBufferSum);

                            awakeSamples[t] = harness.PhysicsSys.AwakeBodies.Count;
                            contactSamples[t] = harness.GetContactCount();
                        }

                        var wallEnd = Stopwatch.GetTimestamp();
                        var procCpuEnd = process.TotalProcessorTime;
                        var gcAllocEnd = GC.GetTotalAllocatedBytes(precise: false);
                        var wallMsPerTick = measureTicks > 0
                            ? (wallEnd - wallStart) * 1000.0 / Stopwatch.Frequency / measureTicks
                            : 0.0;
                        var processCpuMsPerTick = measureTicks > 0
                            ? (procCpuEnd - procCpuStart).TotalMilliseconds / measureTicks
                            : 0.0;
                        var totalGcBytesPerTick = measureTicks > 0
                            ? (double) (gcAllocEnd - gcAllocStart) / measureTicks
                            : 0.0;

                        var snapshotAfter = CaptureSnapshot(
                            entMan, harness.PhysicsSys, harness.GetContactCount, harness.MoveBuffer, mainGrid);

                        var phaseStats = new BenchStats[6];
                        for (var p = 0; p < 6; p++)
                            phaseStats[p] = new BenchStats(PhaseNames[p], phaseSamples[p], allocTotals[p]);

                        double awakeAvg = 0, contactAvg = 0;
                        int awakeMin = int.MaxValue, awakeMax = 0;
                        int contactMin = int.MaxValue, contactMax = 0;
                        for (var t = 0; t < measureTicks; t++)
                        {
                            awakeAvg += awakeSamples[t];
                            contactAvg += contactSamples[t];
                            awakeMin = Math.Min(awakeMin, awakeSamples[t]);
                            awakeMax = Math.Max(awakeMax, awakeSamples[t]);
                            contactMin = Math.Min(contactMin, contactSamples[t]);
                            contactMax = Math.Max(contactMax, contactSamples[t]);
                        }
                        awakeAvg = measureTicks > 0 ? awakeAvg / measureTicks : 0;
                        contactAvg = measureTicks > 0 ? contactAvg / measureTicks : 0;

                        var result = new ConfigResult
                        {
                            Spec = spec,
                            PhaseStats = phaseStats,
                            ControlStats = controlStats,
                            Before = snapshotBefore,
                            After = snapshotAfter,
                            SubstepsActual = actualSubsteps,
                            ParallelActual = actualParallel,
                            TickRateActual = actualTickRate,
                            AwakeMin = awakeMin,
                            AwakeAvg = awakeAvg,
                            AwakeMax = awakeMax,
                            ContactMin = contactMin,
                            ContactAvg = contactAvg,
                            ContactMax = contactMax,
                            MoveBufferPerSubstep = moveBufferSum / Math.Max(1, measureTicks * spec.ExpectedSubsteps),
                            WallMsPerTick = wallMsPerTick,
                            ProcessCpuMsPerTick = processCpuMsPerTick,
                            TotalGcBytesPerTick = totalGcBytesPerTick,
                        };
                        results.Add(result);

                        Console.WriteLine(new string('=', 118));
                        Console.WriteLine($"{spec.Label} | dt={spec.Dt:F4}s, NetTickrate={actualTickRate}, TargetMinimumTickrate={TargetMinTickrate}, substeps={actualSubsteps}, ThreadParallelCount={actualParallel}, ParallelProcessCount={actualParallel}");
                        Console.WriteLine($"Phase samples are per tick (summed over {actualSubsteps} substep(s)/tick), us; alloc B/t is current-thread allocated bytes per tick.");
                        PrintSnapshot("Scene before measure (after warmup)", snapshotBefore);
                        Console.WriteLine($"Scene during measure ({measureTicks} ticks): AwakeBodies min/avg/max={awakeMin}/{awakeAvg:F1}/{awakeMax}, ActiveContacts min/avg/max={contactMin}/{contactAvg:F1}/{contactMax}, MoveBuffer avg/substep={result.MoveBufferPerSubstep:F1}");
                        Console.WriteLine($"Process perf during measure ({measureTicks} ticks): wall={wallMsPerTick:F3} ms/tick, total CPU={processCpuMsPerTick:F3} CPU-ms/tick, GC allocated={totalGcBytesPerTick:F0} B/tick");
                        PrintSnapshot("Scene after measure", snapshotAfter);
                        Console.WriteLine();
                        PrintStatsHeader();
                        var totalMean = phaseStats[5].Mean;
                        for (var p = 0; p < 5; p++)
                            PrintStatsRow(phaseStats[p], totalMean);
                        PrintStatsRow(phaseStats[5], totalMean);
                        Console.WriteLine(new string('-', 114));
                        PrintStatsRow(controlStats, totalMean, showPercent: false);
                        var delta = controlStats.Mean - totalMean;
                        var ratio = totalMean > 0 ? controlStats.Mean / totalMean : 0;
                        var pct = totalMean > 0 ? delta / totalMean * 100.0 : 0;
                        var totalP50 = phaseStats[5].P50;
                        var p50Delta = controlStats.P50 - totalP50;
                        var p50Pct = totalP50 > 0 ? p50Delta / totalP50 * 100.0 : 0;
                        Console.WriteLine($"Control check: sum(phases) mean={totalMean:F1} us, PhysicsSystem.Update(dt) mean={controlStats.Mean:F1} us, delta={delta:+0.0;-0.0;0.0} us ({pct:+0.0;-0.0;0.0}%), ratio={ratio:F3}x; p50 sum={totalP50:F1} us, Update p50={controlStats.P50:F1} us, p50 delta={p50Delta:+0.0;-0.0;0.0} us ({p50Pct:+0.0;-0.0;0.0}%)");
                        Console.WriteLine();
                    }

                    // Scenario B — EntityLookup spatial queries on the same station broadphase.
                    ResetScene(trackedBodies, xformSys, harness.PhysicsSys);

                    var lookup = entMan.System<EntityLookupSystem>();
                    var untypedSet = new HashSet<EntityUid>();
                    var factionSet = new HashSet<Entity<NpcFactionMemberComponent>>();
                    var edibleSet = new HashSet<Entity<IComponent>>();
                    var queryLabels = new[]
                    {
                        $"Untyped 0.6m Dynamic|Static|Approx ({UntypedQueriesPerTick}q/t)",
                        $"Typed NpcFactionMember 8m Uncontained ({FactionQueriesPerTick}q/t)",
                        $"Typed Type Edible 8m All ({EdibleQueriesPerTick}q/t)",
                        "Combined (100q/t)",
                    };
                    var categorySamples = new double[4][];
                    for (var c = 0; c < categorySamples.Length; c++)
                        categorySamples[c] = new double[measureTicks];
                    var categoryAllocs = new long[4];
                    var categoryHits = new long[3];
                    var categoryQueryCounts = new long[3];

                    void RunQueryBatch(double[][]? samples, long[]? allocs, int sampleIndex, bool recordHits)
                    {
                        var hitsU = 0L;
                        var a0 = GC.GetAllocatedBytesForCurrentThread();
                        var t0 = Stopwatch.GetTimestamp();
                        for (var i = 0; i < UntypedQueriesPerTick; i++)
                        {
                            untypedSet.Clear();
                            lookup.GetEntitiesInRange(untypedAnchors[i], UntypedRange, untypedSet,
                                LookupFlags.Dynamic | LookupFlags.Static | LookupFlags.Approximate);
                            if (recordHits) hitsU += untypedSet.Count;
                        }
                        var t1 = Stopwatch.GetTimestamp();
                        var a1 = GC.GetAllocatedBytesForCurrentThread();
                        var untypedUs = TicksToUs(t1 - t0);
                        var untypedAlloc = Math.Max(0, a1 - a0);

                        var hitsF = 0L;
                        a0 = GC.GetAllocatedBytesForCurrentThread();
                        t0 = Stopwatch.GetTimestamp();
                        for (var i = 0; i < FactionQueriesPerTick; i++)
                        {
                            factionSet.Clear();
                            lookup.GetEntitiesInRange<NpcFactionMemberComponent>(
                                factionCoords[i], TypedRange, factionSet, LookupFlags.Uncontained);
                            if (recordHits) hitsF += factionSet.Count;
                        }
                        t1 = Stopwatch.GetTimestamp();
                        a1 = GC.GetAllocatedBytesForCurrentThread();
                        var factionUs = TicksToUs(t1 - t0);
                        var factionAlloc = Math.Max(0, a1 - a0);

                        var hitsE = 0L;
                        a0 = GC.GetAllocatedBytesForCurrentThread();
                        t0 = Stopwatch.GetTimestamp();
                        for (var i = 0; i < EdibleQueriesPerTick; i++)
                        {
                            edibleSet.Clear();
                            lookup.GetEntitiesInRange(typeof(EdibleComponent), edibleCoords[i], TypedRange, edibleSet);
                            if (recordHits) hitsE += edibleSet.Count;
                        }
                        t1 = Stopwatch.GetTimestamp();
                        a1 = GC.GetAllocatedBytesForCurrentThread();
                        var edibleUs = TicksToUs(t1 - t0);
                        var edibleAlloc = Math.Max(0, a1 - a0);

                        if (samples == null || allocs == null || sampleIndex < 0)
                            return;

                        samples[0][sampleIndex] = untypedUs;
                        samples[1][sampleIndex] = factionUs;
                        samples[2][sampleIndex] = edibleUs;
                        samples[3][sampleIndex] = untypedUs + factionUs + edibleUs;
                        allocs[0] += untypedAlloc;
                        allocs[1] += factionAlloc;
                        allocs[2] += edibleAlloc;
                        allocs[3] += untypedAlloc + factionAlloc + edibleAlloc;

                        if (recordHits)
                        {
                            categoryHits[0] += hitsU;
                            categoryHits[1] += hitsF;
                            categoryHits[2] += hitsE;
                            categoryQueryCounts[0] += UntypedQueriesPerTick;
                            categoryQueryCounts[1] += FactionQueriesPerTick;
                            categoryQueryCounts[2] += EdibleQueriesPerTick;
                        }
                    }

                    for (var w = 0; w < warmupTicks; w++)
                        RunQueryBatch(null, null, -1, false);

                    for (var t = 0; t < measureTicks; t++)
                        RunQueryBatch(categorySamples, categoryAllocs, t, true);

                    var queryStats = new BenchStats[4];
                    for (var c = 0; c < 4; c++)
                        queryStats[c] = new BenchStats(queryLabels[c], categorySamples[c], categoryAllocs[c]);

                    Console.WriteLine(new string('=', 118));
                    Console.WriteLine($"Scenario B — EntityLookup spatial queries (delta, warmup={warmupTicks}, iters={measureTicks}, 100 queries/tick)");
                    Console.WriteLine($"{"Category",-58} | {"mean us",9} | {"p50 us",8} | {"p95 us",8} | {"p99 us",8} | {"max us",8} | {"us/query",8} | {"hits/t",7} | {"alloc B/t",10}");
                    Console.WriteLine(new string('-', 148));
                    for (var c = 0; c < 4; c++)
                    {
                        var st = queryStats[c];
                        var qPerTick = c == 0 ? UntypedQueriesPerTick
                            : c == 1 ? FactionQueriesPerTick
                            : c == 2 ? EdibleQueriesPerTick
                            : UntypedQueriesPerTick + FactionQueriesPerTick + EdibleQueriesPerTick;
                        var hitsPerTick = c < 3 ? (double) categoryHits[c] / Math.Max(1, measureTicks)
                            : (double) (categoryHits[0] + categoryHits[1] + categoryHits[2]) / Math.Max(1, measureTicks);
                        Console.WriteLine($"{st.Name,-58} | {st.Mean,9:F1} | {st.P50,8:F1} | {st.P95,8:F1} | {st.P99,8:F1} | {st.Max,8:F1} | {st.Mean / qPerTick,8:F3} | {hitsPerTick,7:F1} | {st.AllocPerTick,10:F0}");
                    }
                    Console.WriteLine();
                    Console.WriteLine($"Scenario B details: queries/tick={UntypedQueriesPerTick + FactionQueriesPerTick + EdibleQueriesPerTick}; totalHits: untyped={categoryHits[0]} ({(double) categoryHits[0] / Math.Max(1, categoryQueryCounts[0]):F2}/q), faction={categoryHits[1]} ({(double) categoryHits[1] / Math.Max(1, categoryQueryCounts[1]):F2}/q), edible={categoryHits[2]} ({(double) categoryHits[2] / Math.Max(1, categoryQueryCounts[2]):F2}/q); totalQueries: untyped={categoryQueryCounts[0]}, faction={categoryQueryCounts[1]}, edible={categoryQueryCounts[2]}");
                    Console.WriteLine();

                    // Summary speedup tables.
                    ConfigResult? FindBySpec(int index) => results.Cast<ConfigResult?>().FirstOrDefault(r => r!.Spec.Index == index);

                    void PrintSpeedupTable(string title, ConfigResult? from, ConfigResult? to)
                    {
                        Console.WriteLine($"=== {title} ===");
                        if (from == null || to == null)
                        {
                            Console.WriteLine("(not available because PHYSICS_PARALLEL filtered this config)");
                            Console.WriteLine();
                            return;
                        }

                        Console.WriteLine($"{from.Spec.Label} -> {to.Spec.Label}");
                        Console.WriteLine($"{"Phase",-22} | {"from mean us",12} | {"to mean us",12} | {"speedup",9} | {"reduction",10}");
                        Console.WriteLine(new string('-', 78));
                        for (var p = 0; p < 6; p++)
                        {
                            var a = from.PhaseStats[p].Mean;
                            var b = to.PhaseStats[p].Mean;
                            var speedup = b > 0 ? a / b : 0.0;
                            var reduction = a > 0 ? (1.0 - b / a) * 100.0 : 0.0;
                            Console.WriteLine($"{PhaseNames[p],-22} | {a,12:F1} | {b,12:F1} | {speedup,8:F2}x | {reduction,9:F1}%");
                        }
                        var ca = from.ControlStats.Mean;
                        var cb = to.ControlStats.Mean;
                        var cspeed = cb > 0 ? ca / cb : 0.0;
                        var cred = ca > 0 ? (1.0 - cb / ca) * 100.0 : 0.0;
                        Console.WriteLine($"{"Control Update(dt)",-22} | {ca,12:F1} | {cb,12:F1} | {cspeed,8:F2}x | {cred,9:F1}%");
                        Console.WriteLine();
                    }

                    PrintSpeedupTable("Summary: thread scaling (20 Hz / 2 substeps, threads=1 -> threads=6)",
                        FindBySpec(1), FindBySpec(2));
                    PrintSpeedupTable("Summary: tickrate scaling (threads=6, 20 Hz / 2 substeps -> 30 Hz / 1 substep)",
                        FindBySpec(2), FindBySpec(3));

                    Console.WriteLine("=== Summary: process-level cost per tick ===");
                    Console.WriteLine($"{"Config",-48} | {"wall ms/tick",13} | {"CPU ms/tick",11} | {"GC B/tick",10}");
                    Console.WriteLine(new string('-', 92));
                    foreach (var result in results)
                    {
                        Console.WriteLine($"{result.Spec.Label,-48} | {result.WallMsPerTick,13:F3} | {result.ProcessCpuMsPerTick,11:F3} | {result.TotalGcBytesPerTick,10:F0}");
                    }
                    Console.WriteLine();
                });
            }
            finally
            {
                await pair.CleanReturnAsync();
            }
        }
        finally
        {
            PoolManager.Shutdown();
        }
    }
}
