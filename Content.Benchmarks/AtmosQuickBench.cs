// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Content.IntegrationTests;
using Content.Server.Atmos;
using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Temperature.Components;
using Content.Server.Temperature.Systems;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.CCVar;
using Content.Shared.Temperature.Components;
using Robust.Server.GameObjects;
using Robust.Shared;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Random;
using Robust.Shared.Utility;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;

namespace Content.Benchmarks;

/// <summary>
/// Local Phase 0 profiler for AtmosphereSystem and TemperatureSystem without BenchmarkDotNet.
/// Keeps Content.Server untouched so baseline measurements are authentic.
/// </summary>
public static class AtmosQuickBench
{
    private const int DefaultIters = 200;
    private const int DefaultStressIters = 120;
    private const int DefaultWarmup = 40;
    private const float DefaultDt = 0.05f;
    private const int NumStates = (int)AtmosphereProcessingState.NumStates;
    private const int BucketTimerWait = NumStates;
    private const int BucketCount = NumStates + 1;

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

    private static float GetEnvFloat(string name, float fallback)
    {
        var raw = Environment.GetEnvironmentVariable(name);
        return float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var val) && val > 0f
            ? val
            : fallback;
    }

    private static double TicksToUs(long ticks) => ticks * 1_000_000.0 / Stopwatch.Frequency;

    private static double Percentile(double[] sorted, double p)
    {
        if (sorted.Length == 0)
            return 0.0;
        var idx = (int)Math.Ceiling(p * sorted.Length) - 1;
        idx = Math.Clamp(idx, 0, sorted.Length - 1);
        return sorted[idx];
    }

    private static string FormatStats(double[] samples)
    {
        if (samples.Length == 0)
            return "n=0";
        var copy = (double[])samples.Clone();
        Array.Sort(copy);
        var sum = 0.0;
        for (var i = 0; i < copy.Length; i++)
            sum += copy[i];
        var mean = sum / copy.Length;
        return $"mean={mean,7:F1} p50={Percentile(copy, 0.50),7:F1} p95={Percentile(copy, 0.95),7:F1} p99={Percentile(copy, 0.99),7:F1} max={copy[^1],8:F1} us";
    }

    private sealed class AtmosAccess
    {
        private readonly FieldInfo _tilesField;
        private readonly FieldInfo _mapTilesField;
        private readonly FieldInfo _activeTilesField;
        private readonly FieldInfo _excitedGroupsField;
        private readonly FieldInfo _hotspotTilesField;
        private readonly FieldInfo _supercondTilesField;
        private readonly FieldInfo _highPressureDeltaField;
        private readonly FieldInfo _deltaPressureEntitiesField;
        private readonly FieldInfo _pipeNetsField;
        private readonly FieldInfo _atmosDevicesField;
        private readonly PropertyInfo _timerProp;
        private readonly PropertyInfo _stateProp;
        private readonly PropertyInfo _pausedProp;

        private readonly FieldInfo _tileAirField;
        private readonly FieldInfo _tileSpaceField;
        private readonly FieldInfo _tileAdjBitsField;
        private readonly FieldInfo _tileAdjTilesField;
        private readonly FieldInfo _tileIndicesField;
        private readonly FieldInfo _tileMapAtmosField;

        private readonly PropertyInfo _excitedGroupsCountProp;
        private readonly PropertyInfo _deltaPressureEntitiesCountProp;
        private readonly PropertyInfo _pipeNetsCountProp;
        private readonly PropertyInfo _atmosDevicesCountProp;

        public AtmosAccess()
        {
            var pub = BindingFlags.Instance | BindingFlags.Public;
            var tGrid = typeof(GridAtmosphereComponent);
            _tilesField = tGrid.GetField("Tiles", pub)!;
            _mapTilesField = tGrid.GetField("MapTiles", pub)!;
            _activeTilesField = tGrid.GetField("ActiveTiles", pub)!;
            _excitedGroupsField = tGrid.GetField("ExcitedGroups", pub)!;
            _hotspotTilesField = tGrid.GetField("HotspotTiles", pub)!;
            _supercondTilesField = tGrid.GetField("SuperconductivityTiles", pub)!;
            _highPressureDeltaField = tGrid.GetField("HighPressureDelta", pub)!;
            _deltaPressureEntitiesField = tGrid.GetField("DeltaPressureEntities", pub)!;
            _pipeNetsField = tGrid.GetField("PipeNets", pub)!;
            _atmosDevicesField = tGrid.GetField("AtmosDevices", pub)!;
            _excitedGroupsCountProp = _excitedGroupsField.FieldType.GetProperty("Count")!;
            _deltaPressureEntitiesCountProp = _deltaPressureEntitiesField.FieldType.GetProperty("Count")!;
            _pipeNetsCountProp = _pipeNetsField.FieldType.GetProperty("Count")!;
            _atmosDevicesCountProp = _atmosDevicesField.FieldType.GetProperty("Count")!;
            _timerProp = tGrid.GetProperty("Timer", pub)!;
            _stateProp = tGrid.GetProperty("State", pub)!;
            _pausedProp = tGrid.GetProperty("ProcessingPaused", pub)!;

            var tTile = typeof(TileAtmosphere);
            _tileAirField = tTile.GetField("Air", pub)!;
            _tileSpaceField = tTile.GetField("Space", pub)!;
            _tileAdjBitsField = tTile.GetField("AdjacentBits", pub)!;
            _tileAdjTilesField = tTile.GetField("AdjacentTiles", pub)!;
            _tileIndicesField = tTile.GetField("GridIndices", pub)!;
            _tileMapAtmosField = tTile.GetField("MapAtmosphere", pub)!;
        }

        public Dictionary<Vector2i, TileAtmosphere> GetTiles(GridAtmosphereComponent comp) =>
            (Dictionary<Vector2i, TileAtmosphere>)_tilesField.GetValue(comp)!;

        public int MapTilesCount(GridAtmosphereComponent comp) => ((HashSet<TileAtmosphere>)_mapTilesField.GetValue(comp)!).Count;
        public int ActiveTilesCount(GridAtmosphereComponent comp) => ((HashSet<TileAtmosphere>)_activeTilesField.GetValue(comp)!).Count;
        public int ExcitedGroupsCount(GridAtmosphereComponent comp) => (int)_excitedGroupsCountProp.GetValue(_excitedGroupsField.GetValue(comp)!)!;
        public int HotspotTilesCount(GridAtmosphereComponent comp) => ((HashSet<TileAtmosphere>)_hotspotTilesField.GetValue(comp)!).Count;
        public int SupercondTilesCount(GridAtmosphereComponent comp) => ((HashSet<TileAtmosphere>)_supercondTilesField.GetValue(comp)!).Count;
        public int HighPressureDeltaCount(GridAtmosphereComponent comp) => ((HashSet<TileAtmosphere>)_highPressureDeltaField.GetValue(comp)!).Count;
        public int DeltaPressureEntitiesCount(GridAtmosphereComponent comp) => (int)_deltaPressureEntitiesCountProp.GetValue(_deltaPressureEntitiesField.GetValue(comp)!)!;
        public int PipeNetsCount(GridAtmosphereComponent comp) => (int)_pipeNetsCountProp.GetValue(_pipeNetsField.GetValue(comp)!)!;
        public int AtmosDevicesCount(GridAtmosphereComponent comp) => (int)_atmosDevicesCountProp.GetValue(_atmosDevicesField.GetValue(comp)!)!;

        public float GetTimer(GridAtmosphereComponent comp) => (float)_timerProp.GetValue(comp)!;
        public AtmosphereProcessingState GetState(GridAtmosphereComponent comp) => (AtmosphereProcessingState)_stateProp.GetValue(comp)!;
        public bool IsPaused(GridAtmosphereComponent comp) => (bool)_pausedProp.GetValue(comp)!;

        public GasMixture? GetAir(TileAtmosphere tile) => (GasMixture?)_tileAirField.GetValue(tile);
        public bool IsSpace(TileAtmosphere tile) => (bool)_tileSpaceField.GetValue(tile)!;
        public AtmosDirection GetAdjBits(TileAtmosphere tile) => (AtmosDirection)_tileAdjBitsField.GetValue(tile)!;
        public TileAtmosphere?[] GetAdjTiles(TileAtmosphere tile) => (TileAtmosphere?[])_tileAdjTilesField.GetValue(tile)!;
        public Vector2i GetIndices(TileAtmosphere tile) => (Vector2i)_tileIndicesField.GetValue(tile)!;
        public bool IsMapAtmos(TileAtmosphere tile) => (bool)_tileMapAtmosField.GetValue(tile)!;
    }

    private sealed class ExposedStats
    {
        public int Sweeps;
        public long TotalEntities;
        public long WithAir;
        public long WithTemp;
        public long DeltaExactZero;
        public long DeltaLt1e3;
        public long DeltaLt1e2;
        public long DeltaLt1e1;
        public long DeltaGe1e1;
        public long QueuedDamageSum;
        public long QueuedDamageBeforeTempSum;
    }

    private sealed class StageStats
    {
        public readonly int[] Runs = new int[BucketCount];
        public readonly double[] TotalUs = new double[BucketCount];
        public readonly double[] MaxUs = new double[BucketCount];
        public readonly long[] TotalAlloc = new long[BucketCount];
        public readonly int[] PausedCount = new int[BucketCount];

        public int HighPressureRuns;
        public double HighPressureTotalUs;
        public double HighPressureMaxUs;
        public long HighPressureAlloc;

        public int ExposedSweeps;
        public double ExposedTotalUs;
        public double ExposedMaxUs;
        public long ExposedAlloc;

        public double TempTotalUs;
        public double TempExposedUs;
        public int TempExposedTicks;
        public double TempNonExposedUs;
        public int TempNonExposedTicks;
        public long TempAlloc;

        public int TicksOver3Ms;
        public int PeakActive;
        public int PeakExcited;
        public int PeakHotspots;
        public int PeakSupercond;
        public int PeakHighPressure;
    }

    private sealed class E2ESummary
    {
        public double AtmosMeanUs;
        public double AtmosP99Us;
        public double AtmosMaxUs;
        public double CombinedMeanUs;
        public double CombinedP99Us;
        public double CombinedMaxUs;
        public double AllocKbPerTick;
    }

    private sealed class ModeResult
    {
        public int Mode;
        public string Label = string.Empty;
        public E2ESummary SteadyE2E = new();
        public StageStats Steady = new();
        public StageStats Breach = new();
        public StageStats Fire = new();
        public double BreachCombinedMeanUs;
        public double BreachCombinedP99Us;
        public double FireCombinedMeanUs;
        public double FireCombinedP99Us;
        public long NativeLinda;
        public long NativeMonstermos;
        public long NativeDeltaPressure;
        public long CSharpSoALinda;
        public long CSharpSoAMonstermos;
        public long CSharpSoADeltaPressure;
        public long ShadowChecks;
        public long ShadowMismatches;
        public float ShadowMaxDiff;
        public long Fallbacks;
    }

    private static string ResolveNativeLib()
    {
        var explicitLib = Environment.GetEnvironmentVariable("ATMOS_NATIVE_LIB");
        if (!string.IsNullOrWhiteSpace(explicitLib))
            return explicitLib;

        var env = Environment.GetEnvironmentVariable("ATMOS_CORE_LIB");
        if (!string.IsNullOrWhiteSpace(env))
            return env;

        var fileName = OperatingSystem.IsWindows() ? "atmos_core.dll"
            : OperatingSystem.IsMacOS() ? "libatmos_core.dylib" : "libatmos_core.so";
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir != null; i++)
        {
            var candidate = Path.Combine(dir.FullName, "Tools", "native", "atmos-core", fileName);
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        return string.Empty;
    }

    private static string ModeLabel(int mode) => mode switch
    {
        0 => "0 base",
        1 => "1 Shadow",
        2 => "2 Blood SoA+Fast",
        3 => "3 C# SoA+Fast",
        _ => $"{mode} unknown",
    };

    private static double StageAvg(StageStats s, AtmosphereProcessingState st)
    {
        var b = (int)st;
        return s.Runs[b] == 0 ? 0.0 : s.TotalUs[b] / s.Runs[b];
    }

    private static double ExposedAvg(StageStats s) => s.ExposedSweeps == 0 ? 0.0 : s.ExposedTotalUs / s.ExposedSweeps;

    private static double Speedup(double baseVal, double otherVal) => otherVal <= 0.0 ? 0.0 : baseVal / otherVal;

    public static async Task RunAsync(string mapArg)
    {
#if !DEBUG
        ProgramShared.PathOffset = "";
#endif
        var mapPath = ResolveMapPath(mapArg);
        var iters = GetEnvInt("ATMOS_ITERS", DefaultIters);
        var stressIters = GetEnvInt("ATMOS_STRESS_ITERS", DefaultStressIters);
        var warmup = GetEnvInt("ATMOS_WARMUP", DefaultWarmup);
        var dt = GetEnvFloat("ATMOS_DT", DefaultDt);
        var parallelEnv = Environment.GetEnvironmentVariable("ATMOS_PARALLEL");
        var threadParallel = int.TryParse(parallelEnv, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tp)
            ? tp
            : 0;
        var compare = Environment.GetEnvironmentVariable("ATMOS_COMPARE") == "1";
        var nativeLib = ResolveNativeLib();

        var modes = compare
            ? new[] { 0, 3, 2, 1 }
            : new[] { int.TryParse(Environment.GetEnvironmentVariable("ATMOS_NATIVE"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var nm) ? nm : 0 };

        PoolManager.Startup();
        try
        {
            var results = new List<ModeResult>(modes.Length);
            foreach (var mode in modes)
            {
                var r = await RunSingleModeAsync(mapArg, mapPath, mode, nativeLib, iters, stressIters, warmup, dt, parallelEnv, threadParallel);
                results.Add(r);
            }

            if (compare)
                PrintCompareTable(mapArg, results);
        }
        finally
        {
            PoolManager.Shutdown();
        }
    }

    private static async Task<ModeResult> RunSingleModeAsync(
        string mapArg,
        string mapPath,
        int mode,
        string nativeLib,
        int iters,
        int stressIters,
        int warmup,
        float dt,
        string? parallelEnv,
        int threadParallel)
    {
        var logOut = Environment.GetEnvironmentVariable("ATMOS_DEBUG") != null ? Console.Out : StreamWriter.Null;
        var pair = await PoolManager.GetServerClient(
            new PoolSettings { Dirty = true },
            testContext: new ExternalTestContext($"AtmosQuick_m{mode}", logOut));
        var modeResult = new ModeResult { Mode = mode, Label = ModeLabel(mode) };
        try
        {
            var entMan = pair.Server.ResolveDependency<IEntityManager>();
            if (parallelEnv != null)
                pair.Server.CfgMan.SetCVar(CVars.ThreadParallelCount, threadParallel);
            pair.Server.ResolveDependency<IRobustRandom>().SetSeed(42);

            await pair.Server.WaitPost(() =>
            {
                var path = new ResPath(mapPath);
                var opts = DeserializationOptions.Default with { InitializeMaps = true };
                if (!entMan.System<MapLoaderSystem>().TryLoadMap(path, out _, out _, opts))
                    throw new Exception($"Map load failed: {mapPath}");
            });

            await pair.Server.WaitRunTicks(40);

            await pair.Server.WaitPost(() =>
            {
                var access = new AtmosAccess();
                var atmosSys = entMan.System<AtmosphereSystem>();
                var tempSys = entMan.System<TemperatureSystem>();
                var mapSys = entMan.System<MapSystem>();
                var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var tAtmos = typeof(AtmosphereSystem);
                var resetNative = (Action)Delegate.CreateDelegate(
                    typeof(Action),
                    atmosSys,
                    tAtmos.GetMethod("ResetNativeForTests", flags)!);
                T GetAtmosProp<T>(string name) => (T)tAtmos.GetProperty(name, flags)!.GetValue(atmosSys)!;

                resetNative();
                if (!string.IsNullOrWhiteSpace(nativeLib))
                    pair.Server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNativeLib, nativeLib);
                pair.Server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNative, mode);

                var updateProcessing = (Action<float>)Delegate.CreateDelegate(
                    typeof(Action<float>),
                    atmosSys,
                    typeof(AtmosphereSystem).GetMethod("UpdateProcessing", flags)!);
                var updateHighPressure = (Action<float>)Delegate.CreateDelegate(
                    typeof(Action<float>),
                    atmosSys,
                    typeof(AtmosphereSystem).GetMethod("UpdateHighPressure", flags)!);
                var exposedTimerField = typeof(AtmosphereSystem).GetField("_exposedTimer", flags)!;
                var exposedDelayField = typeof(AtmosphereSystem).GetField("ExposedUpdateDelay", BindingFlags.Static | BindingFlags.NonPublic);
                var exposedDelay = exposedDelayField != null ? (float)exposedDelayField.GetValue(null)! : 1f;
                var tempQuery = entMan.GetEntityQuery<TemperatureComponent>();

                // Locate main simulated grid with the most tiles.
                var gridList = new List<(EntityUid Uid, GridAtmosphereComponent Atmos, GasTileOverlayComponent Overlay, MapGridComponent Grid, TransformComponent Xform, int TileCount)>();
                var gridQuery = entMan.EntityQueryEnumerator<GridAtmosphereComponent, GasTileOverlayComponent, MapGridComponent, TransformComponent>();
                while (gridQuery.MoveNext(out var uid, out var ga, out var overlay, out var grid, out var xform))
                {
                    gridList.Add((uid, ga, overlay, grid, xform, access.GetTiles(ga).Count));
                }
                if (gridList.Count == 0)
                    throw new Exception($"No GridAtmosphereComponent found on {mapPath}");

                var main = gridList.OrderByDescending(g => g.TileCount).First();
                var mainAtmos = main.Atmos;
                var mainUid = main.Uid;
                var mainMapUid = main.Xform.MapUid;

                // Warm up steady state.
                for (var i = 0; i < warmup; i++)
                {
                    atmosSys.Update(dt);
                    tempSys.Update(dt);
                }

                Console.WriteLine();
                Console.WriteLine($"==================== MODE: {modeResult.Label} ====================");
                PrintHeader(mapArg, mapPath, threadParallel, dt, iters, stressIters, warmup, entMan, atmosSys, access, gridList.Count, main);

                // Scenario 1: Steady-state End-to-End (default AtmosMaxProcessTime).
                Console.WriteLine();
                Console.WriteLine("=== Scenario 1: Steady-State ===");
                modeResult.SteadyE2E = RunEndToEndPass("Steady E2E", iters, dt, atmosSys, tempSys, exposedTimerField, exposedDelay);

                var steadyExposed = new ExposedStats();
                modeResult.Steady = RunBreakdownPass(
                    "Steady Breakdown",
                    iters,
                    dt,
                    entMan,
                    atmosSys,
                    tempSys,
                    access,
                    mainAtmos,
                    updateProcessing,
                    updateHighPressure,
                    exposedTimerField,
                    exposedDelay,
                    tempQuery,
                    steadyExposed,
                    out _,
                    out _);
                PrintStageStats("Steady Breakdown", iters, modeResult.Steady);
                PrintExposedDiagnostics(steadyExposed);

                var origMaxProcessTime = pair.Server.CfgMan.GetCVar(CCVars.AtmosMaxProcessTime);
                try
                {
                    // Keep the normal tick budget unless an uncapped profiling pass was requested.
                    var stressBudget = GetEnvFloat("ATMOS_STRESS_BUDGET_MS", origMaxProcessTime);
                    pair.Server.CfgMan.SetCVar(CCVars.AtmosMaxProcessTime, stressBudget);

                    var usedCoords = new HashSet<Vector2i>();

                    // Scenario 2: Pressure Wave + Space Breach Stress.
                    Console.WriteLine();
                    Console.WriteLine($"=== Scenario 2: Pressure Wave + Space Breach Stress (MaxProcessTime={stressBudget:F2}ms) ===");
                    var breachSeed = SetupPressureAndBreach(entMan, atmosSys, mapSys, access, mainUid, mainAtmos, main.Overlay, main.Grid, mainMapUid, usedCoords);
                    var breachExposed = new ExposedStats();
                    modeResult.Breach = RunBreakdownPass(
                        "Breach Stress",
                        stressIters,
                        dt,
                        entMan,
                        atmosSys,
                        tempSys,
                        access,
                        mainAtmos,
                        updateProcessing,
                        updateHighPressure,
                        exposedTimerField,
                        exposedDelay,
                        tempQuery,
                        breachExposed,
                        out modeResult.BreachCombinedMeanUs,
                        out modeResult.BreachCombinedP99Us);
                    PrintStageStats("Breach Stress", stressIters, modeResult.Breach);
                    PrintExposedDiagnostics(breachExposed);

                    // Scenario 3: Plasma Fire + Superconductivity Stress.
                    Console.WriteLine();
                    Console.WriteLine($"=== Scenario 3: Plasma Fire + Superconductivity Stress (MaxProcessTime={stressBudget:F2}ms) ===");
                    SetupPlasmaFire(atmosSys, access, mainUid, mainAtmos, main.Overlay, mainMapUid, usedCoords, breachSeed);
                    var fireExposed = new ExposedStats();
                    modeResult.Fire = RunBreakdownPass(
                        "Plasma Fire Stress",
                        stressIters,
                        dt,
                        entMan,
                        atmosSys,
                        tempSys,
                        access,
                        mainAtmos,
                        updateProcessing,
                        updateHighPressure,
                        exposedTimerField,
                        exposedDelay,
                        tempQuery,
                        fireExposed,
                        out modeResult.FireCombinedMeanUs,
                        out modeResult.FireCombinedP99Us);
                    PrintStageStats("Plasma Fire Stress", stressIters, modeResult.Fire);
                    PrintExposedDiagnostics(fireExposed);
                }
                finally
                {
                    pair.Server.CfgMan.SetCVar(CCVars.AtmosMaxProcessTime, origMaxProcessTime);
                }

                modeResult.NativeLinda = GetAtmosProp<long>("NativeLindaRuns");
                modeResult.NativeMonstermos = GetAtmosProp<long>("NativeMonstermosRuns");
                modeResult.NativeDeltaPressure = GetAtmosProp<long>("NativeDeltaPressureRuns");
                modeResult.CSharpSoALinda = GetAtmosProp<long>("CSharpSoALindaRuns");
                modeResult.CSharpSoAMonstermos = GetAtmosProp<long>("CSharpSoAMonstermosRuns");
                modeResult.CSharpSoADeltaPressure = GetAtmosProp<long>("CSharpSoADeltaPressureRuns");
                modeResult.ShadowChecks = GetAtmosProp<long>("NativeShadowChecks");
                modeResult.ShadowMismatches = GetAtmosProp<long>("NativeShadowMismatches");
                modeResult.ShadowMaxDiff = GetAtmosProp<float>("NativeShadowMaxDiff");
                modeResult.Fallbacks = GetAtmosProp<long>("NativeFallbacks");

                Console.WriteLine($"  Backend counters: native(L={modeResult.NativeLinda}, M={modeResult.NativeMonstermos}, DP={modeResult.NativeDeltaPressure}), csharpSoA(L={modeResult.CSharpSoALinda}, M={modeResult.CSharpSoAMonstermos}, DP={modeResult.CSharpSoADeltaPressure}), shadow(checks={modeResult.ShadowChecks}, mismatch={modeResult.ShadowMismatches}, maxDiff={modeResult.ShadowMaxDiff:G6}), fallbacks={modeResult.Fallbacks}");

                Console.WriteLine($"  LINDA: compared tiles={GetAtmosProp<long>("LindaShadowComparedTiles")}, skipped tiles (reaction-connected)={GetAtmosProp<long>("LindaShadowReactionSkips")}, skipped Z-Atmos passes={GetAtmosProp<long>("LindaZAtmosSkips")}");
                pair.Server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNative, 0);

                if (mode == 2)
                {
                    if (modeResult.Fallbacks > 0)
                        throw new Exception($"Blood cutover mode fell back {modeResult.Fallbacks} times!");
                    if (modeResult.NativeLinda + modeResult.NativeMonstermos + modeResult.NativeDeltaPressure == 0)
                        throw new Exception("Blood cutover mode recorded 0 native runs!");
                }
                else if (mode == 3)
                {
                    if (modeResult.CSharpSoALinda + modeResult.CSharpSoAMonstermos + modeResult.CSharpSoADeltaPressure == 0)
                        throw new Exception("C# SoA mode recorded 0 runs!");
                }
                else if (mode == 1)
                {
                    if (modeResult.Fallbacks > 0)
                        throw new Exception($"Shadow mode fell back {modeResult.Fallbacks} times!");
                    if (modeResult.ShadowChecks == 0)
                        throw new Exception("Shadow mode recorded 0 checks!");
                    if (modeResult.ShadowMismatches > 0)
                        throw new Exception($"Shadow mode recorded {modeResult.ShadowMismatches} mismatches (maxDiff={modeResult.ShadowMaxDiff})!");
                }
            });
        }
        finally
        {
            try
            {
                await pair.DisposeAsync();
            }
            catch
            {
                // Ignore NUnit teardown assertions from pool recycling in standalone benchmark.
            }
        }
        return modeResult;
    }

    private static void PrintCompareTable(string mapArg, List<ModeResult> results)
    {
        var b0 = results.FirstOrDefault(r => r.Mode == 0);
        var b2 = results.FirstOrDefault(r => r.Mode == 2);
        var b3 = results.FirstOrDefault(r => r.Mode == 3);

        Console.WriteLine();
        Console.WriteLine($"==================== ATMOS_COMPARE SUMMARY: {mapArg} ====================");
        Console.WriteLine($"{"Mode",-17} | {"E2E mean",8} {"E2E p99",8} {"E2E max",8} {"KB/t",6} | {"Dev",7} {"Act",7} {"DP",7} {"Eq",7} {"Exp",7} | {"BrMean",7} {"BrP99",7} | {"FiHot",7} {"FiAct",7} {"FiEq",7} {"FiDP",7} {"FiMean",7} {"FiP99",7} | {"Fallbk",6} {"MaxDiff",9}");
        Console.WriteLine(new string('-', 190));
        foreach (var r in results)
        {
            Console.WriteLine(
                $"{r.Label,-17} | {r.SteadyE2E.CombinedMeanUs,8:F1} {r.SteadyE2E.CombinedP99Us,8:F1} {r.SteadyE2E.CombinedMaxUs,8:F1} {r.SteadyE2E.AllocKbPerTick,6:F1} | "
                + $"{StageAvg(r.Steady, AtmosphereProcessingState.AtmosDevices),7:F1} {StageAvg(r.Steady, AtmosphereProcessingState.ActiveTiles),7:F1} {StageAvg(r.Steady, AtmosphereProcessingState.DeltaPressure),7:F1} {StageAvg(r.Steady, AtmosphereProcessingState.TileEqualize),7:F1} {ExposedAvg(r.Steady),7:F1} | "
                + $"{r.BreachCombinedMeanUs,7:F1} {r.BreachCombinedP99Us,7:F1} | "
                + $"{StageAvg(r.Fire, AtmosphereProcessingState.Hotspots),7:F1} {StageAvg(r.Fire, AtmosphereProcessingState.ActiveTiles),7:F1} {StageAvg(r.Fire, AtmosphereProcessingState.TileEqualize),7:F1} {StageAvg(r.Fire, AtmosphereProcessingState.DeltaPressure),7:F1} {r.FireCombinedMeanUs,7:F1} {r.FireCombinedP99Us,7:F1} | "
                + $"{r.Fallbacks,6} {r.ShadowMaxDiff,9:G4}");
        }

        if (b0 != null && b2 != null && b3 != null)
        {
            Console.WriteLine();
            Console.WriteLine("Speedups (higher is faster):");
            void PrintRatio(string name, double v0, double v3, double v2)
            {
                Console.WriteLine($"  {name,-22}: 0/2={Speedup(v0, v2),5:F2}x  0/3={Speedup(v0, v3),5:F2}x  3/2={Speedup(v3, v2),5:F2}x");
            }
            PrintRatio("Steady E2E mean", b0.SteadyE2E.CombinedMeanUs, b3.SteadyE2E.CombinedMeanUs, b2.SteadyE2E.CombinedMeanUs);
            PrintRatio("Steady E2E p99", b0.SteadyE2E.CombinedP99Us, b3.SteadyE2E.CombinedP99Us, b2.SteadyE2E.CombinedP99Us);
            PrintRatio("Steady AtmosDevices", StageAvg(b0.Steady, AtmosphereProcessingState.AtmosDevices), StageAvg(b3.Steady, AtmosphereProcessingState.AtmosDevices), StageAvg(b2.Steady, AtmosphereProcessingState.AtmosDevices));
            PrintRatio("Steady ActiveTiles", StageAvg(b0.Steady, AtmosphereProcessingState.ActiveTiles), StageAvg(b3.Steady, AtmosphereProcessingState.ActiveTiles), StageAvg(b2.Steady, AtmosphereProcessingState.ActiveTiles));
            PrintRatio("Steady DeltaPressure", StageAvg(b0.Steady, AtmosphereProcessingState.DeltaPressure), StageAvg(b3.Steady, AtmosphereProcessingState.DeltaPressure), StageAvg(b2.Steady, AtmosphereProcessingState.DeltaPressure));
            PrintRatio("Steady TileEqualize", StageAvg(b0.Steady, AtmosphereProcessingState.TileEqualize), StageAvg(b3.Steady, AtmosphereProcessingState.TileEqualize), StageAvg(b2.Steady, AtmosphereProcessingState.TileEqualize));
            PrintRatio("Breach Combined mean", b0.BreachCombinedMeanUs, b3.BreachCombinedMeanUs, b2.BreachCombinedMeanUs);
            PrintRatio("Fire Hotspots", StageAvg(b0.Fire, AtmosphereProcessingState.Hotspots), StageAvg(b3.Fire, AtmosphereProcessingState.Hotspots), StageAvg(b2.Fire, AtmosphereProcessingState.Hotspots));
            PrintRatio("Fire ActiveTiles", StageAvg(b0.Fire, AtmosphereProcessingState.ActiveTiles), StageAvg(b3.Fire, AtmosphereProcessingState.ActiveTiles), StageAvg(b2.Fire, AtmosphereProcessingState.ActiveTiles));
            PrintRatio("Fire TileEqualize", StageAvg(b0.Fire, AtmosphereProcessingState.TileEqualize), StageAvg(b3.Fire, AtmosphereProcessingState.TileEqualize), StageAvg(b2.Fire, AtmosphereProcessingState.TileEqualize));
            PrintRatio("Fire Combined mean", b0.FireCombinedMeanUs, b3.FireCombinedMeanUs, b2.FireCombinedMeanUs);
            PrintRatio("Fire Combined p99", b0.FireCombinedP99Us, b3.FireCombinedP99Us, b2.FireCombinedP99Us);
        }
    }

    private static void PrintHeader(
        string mapArg,
        string mapPath,
        int threadParallel,
        float dt,
        int iters,
        int stressIters,
        int warmup,
        IEntityManager entMan,
        AtmosphereSystem atmosSys,
        AtmosAccess access,
        int gridCount,
        (EntityUid Uid, GridAtmosphereComponent Atmos, GasTileOverlayComponent Overlay, MapGridComponent Grid, TransformComponent Xform, int TileCount) main)
    {
        var ga = main.Atmos;
        Console.WriteLine($"=== AtmosQuickBench: map={mapArg} ({mapPath}) ===");
        Console.WriteLine($"Config: threadParallel={threadParallel}, dt={dt:F4}s, iters={iters}, stressIters={stressIters}, warmup={warmup}");
        Console.WriteLine($"CVars: AtmosTickRate={atmosSys.AtmosTickRate:F1} (AtmosTime={atmosSys.AtmosTime:F4}s), AtmosMaxProcessTime={atmosSys.AtmosMaxProcessTime:F2}ms, MonstermosEq={atmosSys.MonstermosEqualization}, ExcitedGroups={atmosSys.ExcitedGroups}, Superconduction={atmosSys.Superconduction}, DeltaPressureDamage={atmosSys.DeltaPressureDamage}");
        Console.WriteLine($"Grids: count={gridCount}, main={main.Uid} Tiles={main.TileCount}, MapTiles={access.MapTilesCount(ga)}, Active={access.ActiveTilesCount(ga)}, Excited={access.ExcitedGroupsCount(ga)}, Hotspots={access.HotspotTilesCount(ga)}, Supercond={access.SupercondTilesCount(ga)}, HighPressure={access.HighPressureDeltaCount(ga)}, DeltaPressureEnts={access.DeltaPressureEntitiesCount(ga)}, PipeNets={access.PipeNetsCount(ga)}, Devices={access.AtmosDevicesCount(ga)}");
        Console.WriteLine($"ECS Counts: AtmosExposed={entMan.Count<AtmosExposedComponent>()}, Temperature={entMan.Count<TemperatureComponent>()}, InternalTemperature={entMan.Count<InternalTemperatureComponent>()}, TemperatureDamage={entMan.Count<TemperatureDamageComponent>()}, Flammable={entMan.Count<FlammableComponent>()}");
    }

    private static E2ESummary RunEndToEndPass(
        string label,
        int iters,
        float dt,
        AtmosphereSystem atmosSys,
        TemperatureSystem tempSys,
        FieldInfo exposedTimerField,
        float exposedDelay)
    {
        var atmosSamples = new double[iters];
        var tempSamples = new double[iters];
        var totalSamples = new double[iters];

        var expAtmos = new List<double>();
        var expTemp = new List<double>();
        var expTotal = new List<double>();
        var nonAtmos = new List<double>();
        var nonTemp = new List<double>();
        var nonTotal = new List<double>();

        var gen0Before = GC.CollectionCount(0);
        var allocBefore = GC.GetTotalAllocatedBytes(true);

        for (var i = 0; i < iters; i++)
        {
            var timerBefore = (float)exposedTimerField.GetValue(atmosSys)!;
            var isExposedTick = timerBefore + dt >= exposedDelay;

            var t0 = Stopwatch.GetTimestamp();
            atmosSys.Update(dt);
            var t1 = Stopwatch.GetTimestamp();
            tempSys.Update(dt);
            var t2 = Stopwatch.GetTimestamp();

            var aUs = TicksToUs(t1 - t0);
            var tUs = TicksToUs(t2 - t1);
            var sumUs = aUs + tUs;

            atmosSamples[i] = aUs;
            tempSamples[i] = tUs;
            totalSamples[i] = sumUs;

            if (isExposedTick)
            {
                expAtmos.Add(aUs);
                expTemp.Add(tUs);
                expTotal.Add(sumUs);
            }
            else
            {
                nonAtmos.Add(aUs);
                nonTemp.Add(tUs);
                nonTotal.Add(sumUs);
            }
        }

        var alloc = GC.GetTotalAllocatedBytes(true) - allocBefore;
        var gen0 = GC.CollectionCount(0) - gen0Before;

        Console.WriteLine($"{label} ({iters} ticks, alloc={alloc / 1024.0 / iters:F2} KB/tick, gen0={(double)gen0 / iters:F3}):");
        Console.WriteLine($"  Atmos   : {FormatStats(atmosSamples)}");
        Console.WriteLine($"  Temp    : {FormatStats(tempSamples)}");
        Console.WriteLine($"  Combined: {FormatStats(totalSamples)}");
        Console.WriteLine($"  Exposed ticks ({expTotal.Count,2}): Atmos={Avg(expAtmos):F1} us, Temp={Avg(expTemp):F1} us, Combined={Avg(expTotal):F1} us");
        Console.WriteLine($"  Non-exp ticks ({nonTotal.Count,3}): Atmos={Avg(nonAtmos):F1} us, Temp={Avg(nonTemp):F1} us, Combined={Avg(nonTotal):F1} us");

        var aCopy = (double[])atmosSamples.Clone();
        Array.Sort(aCopy);
        var cCopy = (double[])totalSamples.Clone();
        Array.Sort(cCopy);
        return new E2ESummary
        {
            AtmosMeanUs = aCopy.Average(),
            AtmosP99Us = Percentile(aCopy, 0.99),
            AtmosMaxUs = aCopy[^1],
            CombinedMeanUs = cCopy.Average(),
            CombinedP99Us = Percentile(cCopy, 0.99),
            CombinedMaxUs = cCopy[^1],
            AllocKbPerTick = alloc / 1024.0 / iters,
        };
    }

    private static double Avg(List<double> list) => list.Count == 0 ? 0.0 : list.Average();

    private static StageStats RunBreakdownPass(
        string label,
        int iters,
        float dt,
        IEntityManager entMan,
        AtmosphereSystem atmosSys,
        TemperatureSystem tempSys,
        AtmosAccess access,
        GridAtmosphereComponent mainAtmos,
        Action<float> updateProcessing,
        Action<float> updateHighPressure,
        FieldInfo exposedTimerField,
        float exposedDelay,
        EntityQuery<TemperatureComponent> tempQuery,
        ExposedStats expStats,
        out double combinedMeanUs,
        out double combinedP99Us)
    {
        var stats = new StageStats();
        var atmosSamples = new double[iters];
        var tempSamples = new double[iters];
        var totalSamples = new double[iters];
        var gen0Before = GC.CollectionCount(0);
        var allocBefore = GC.GetTotalAllocatedBytes(true);

        for (var i = 0; i < iters; i++)
        {
            var preTimer = access.GetTimer(mainAtmos);
            var preState = access.GetState(mainAtmos);
            var bucket = preTimer + dt < atmosSys.AtmosTime ? BucketTimerWait : (int)preState;

            var alloc0 = GC.GetTotalAllocatedBytes(true);
            var t0 = Stopwatch.GetTimestamp();
            updateProcessing(dt);
            var t1 = Stopwatch.GetTimestamp();
            var alloc1 = GC.GetTotalAllocatedBytes(true);

            var procUs = TicksToUs(t1 - t0);
            stats.Runs[bucket]++;
            stats.TotalUs[bucket] += procUs;
            if (procUs > stats.MaxUs[bucket])
                stats.MaxUs[bucket] = procUs;
            stats.TotalAlloc[bucket] += alloc1 - alloc0;
            if (access.IsPaused(mainAtmos))
                stats.PausedCount[bucket]++;

            var hpAlloc0 = GC.GetTotalAllocatedBytes(true);
            var hp0 = Stopwatch.GetTimestamp();
            updateHighPressure(dt);
            var hp1 = Stopwatch.GetTimestamp();
            var hpAlloc1 = GC.GetTotalAllocatedBytes(true);
            var hpUs = TicksToUs(hp1 - hp0);
            stats.HighPressureRuns++;
            stats.HighPressureTotalUs += hpUs;
            if (hpUs > stats.HighPressureMaxUs)
                stats.HighPressureMaxUs = hpUs;
            stats.HighPressureAlloc += hpAlloc1 - hpAlloc0;

            // Inline AtmosExposed sweep replicating AtmosphereSystem.Update lines 110-127.
            var timer = (float)exposedTimerField.GetValue(atmosSys)! + dt;
            var didExposed = false;
            var expUs = 0.0;
            if (timer >= exposedDelay)
            {
                didExposed = true;
                var eAlloc0 = GC.GetTotalAllocatedBytes(true);
                var e0 = Stopwatch.GetTimestamp();
                var query = entMan.EntityQueryEnumerator<AtmosExposedComponent, TransformComponent>();
                while (query.MoveNext(out var uid, out _, out var transform))
                {
                    expStats.TotalEntities++;
                    var air = atmosSys.GetContainingMixture((uid, transform));
                    if (air == null)
                        continue;

                    expStats.WithAir++;
                    if (tempQuery.TryGetComponent(uid, out var temp))
                    {
                        expStats.WithTemp++;
                        var diff = MathF.Abs(air.Temperature - temp.CurrentTemperature);
                        if (diff == 0f)
                            expStats.DeltaExactZero++;
                        else if (diff < 0.001f)
                            expStats.DeltaLt1e3++;
                        else if (diff < 0.01f)
                            expStats.DeltaLt1e2++;
                        else if (diff < 0.1f)
                            expStats.DeltaLt1e1++;
                        else
                            expStats.DeltaGe1e1++;
                    }

                    var updateEvent = new AtmosExposedUpdateEvent(transform.Coordinates, air, transform);
                    entMan.EventBus.RaiseLocalEvent(uid, ref updateEvent);
                }
                var e1 = Stopwatch.GetTimestamp();
                var eAlloc1 = GC.GetTotalAllocatedBytes(true);

                expUs = TicksToUs(e1 - e0);
                stats.ExposedSweeps++;
                stats.ExposedTotalUs += expUs;
                if (expUs > stats.ExposedMaxUs)
                    stats.ExposedMaxUs = expUs;
                stats.ExposedAlloc += eAlloc1 - eAlloc0;

                expStats.Sweeps++;
                expStats.QueuedDamageSum += tempSys.ShouldUpdateDamage.Count;
                timer -= exposedDelay;
            }
            exposedTimerField.SetValue(atmosSys, timer);

            expStats.QueuedDamageBeforeTempSum += tempSys.ShouldUpdateDamage.Count;
            var tmAlloc0 = GC.GetTotalAllocatedBytes(true);
            var tm0 = Stopwatch.GetTimestamp();
            tempSys.Update(dt);
            var tm1 = Stopwatch.GetTimestamp();
            var tmAlloc1 = GC.GetTotalAllocatedBytes(true);
            var tmUs = TicksToUs(tm1 - tm0);
            stats.TempTotalUs += tmUs;
            stats.TempAlloc += tmAlloc1 - tmAlloc0;
            if (didExposed)
            {
                stats.TempExposedUs += tmUs;
                stats.TempExposedTicks++;
            }
            else
            {
                stats.TempNonExposedUs += tmUs;
                stats.TempNonExposedTicks++;
            }

            var aTotal = procUs + hpUs + expUs;
            var combined = aTotal + tmUs;
            atmosSamples[i] = aTotal;
            tempSamples[i] = tmUs;
            totalSamples[i] = combined;
            if (combined > 3000.0)
                stats.TicksOver3Ms++;

            stats.PeakActive = Math.Max(stats.PeakActive, access.ActiveTilesCount(mainAtmos));
            stats.PeakExcited = Math.Max(stats.PeakExcited, access.ExcitedGroupsCount(mainAtmos));
            stats.PeakHotspots = Math.Max(stats.PeakHotspots, access.HotspotTilesCount(mainAtmos));
            stats.PeakSupercond = Math.Max(stats.PeakSupercond, access.SupercondTilesCount(mainAtmos));
            stats.PeakHighPressure = Math.Max(stats.PeakHighPressure, access.HighPressureDeltaCount(mainAtmos));
        }

        var totalAlloc = GC.GetTotalAllocatedBytes(true) - allocBefore;
        var gen0 = GC.CollectionCount(0) - gen0Before;
        Console.WriteLine($"{label} ({iters} ticks, alloc={totalAlloc / 1024.0 / iters:F2} KB/tick, gen0={(double)gen0 / iters:F3}, ticks>3ms={stats.TicksOver3Ms}):");
        Console.WriteLine($"  Atmos   : {FormatStats(atmosSamples)}");
        Console.WriteLine($"  Temp    : {FormatStats(tempSamples)}");
        Console.WriteLine($"  Combined: {FormatStats(totalSamples)}");
        Console.WriteLine($"  Peaks   : Active={stats.PeakActive}, Excited={stats.PeakExcited}, Hotspots={stats.PeakHotspots}, Supercond={stats.PeakSupercond}, HighPressure={stats.PeakHighPressure}");
        var cCopy = (double[])totalSamples.Clone();
        Array.Sort(cCopy);
        combinedMeanUs = cCopy.Average();
        combinedP99Us = Percentile(cCopy, 0.99);
        return stats;
    }

    private static void PrintStageStats(string label, int iters, StageStats s)
    {
        Console.WriteLine($"  Stage breakdown ({label}):");
        for (var b = 0; b < BucketCount; b++)
        {
            if (s.Runs[b] == 0)
                continue;
            var name = b == BucketTimerWait ? "TimerWait" : ((AtmosphereProcessingState)b).ToString();
            var avgUs = s.TotalUs[b] / s.Runs[b];
            var avgKb = s.TotalAlloc[b] / 1024.0 / s.Runs[b];
            Console.WriteLine($"    {name,-18}: runs={s.Runs[b],3}, avg={avgUs,7:F1} us, max={s.MaxUs[b],8:F1} us, total={s.TotalUs[b] / 1000.0,6:F2} ms, alloc={avgKb,6:F2} KB/run, paused={s.PausedCount[b]}");
        }
        Console.WriteLine($"    {"HighPressure",-18}: runs={s.HighPressureRuns,3}, avg={s.HighPressureTotalUs / Math.Max(1, s.HighPressureRuns),7:F1} us, max={s.HighPressureMaxUs,8:F1} us, alloc={s.HighPressureAlloc / 1024.0 / Math.Max(1, s.HighPressureRuns),6:F2} KB/run");
        if (s.ExposedSweeps > 0)
            Console.WriteLine($"    {"AtmosExposed",-18}: runs={s.ExposedSweeps,3}, avg={s.ExposedTotalUs / s.ExposedSweeps,7:F1} us, max={s.ExposedMaxUs,8:F1} us, alloc={s.ExposedAlloc / 1024.0 / s.ExposedSweeps,6:F2} KB/run");
        Console.WriteLine($"    {"Temp.Update",-18}: avg={s.TempTotalUs / iters,7:F1} us/tick (exposed={s.TempExposedUs / Math.Max(1, s.TempExposedTicks),7:F1} us [{s.TempExposedTicks}], non-exp={s.TempNonExposedUs / Math.Max(1, s.TempNonExposedTicks),7:F1} us [{s.TempNonExposedTicks}]), alloc={s.TempAlloc / 1024.0 / iters,6:F2} KB/tick");
    }

    private static void PrintExposedDiagnostics(ExposedStats e)
    {
        if (e.Sweeps == 0)
            return;
        var inv = 1.0 / e.Sweeps;
        Console.WriteLine($"  AtmosExposed diagnostics (avg/sweep over {e.Sweeps} sweeps): total={e.TotalEntities * inv:F1}, withAir={e.WithAir * inv:F1}, withTemp={e.WithTemp * inv:F1}");
        if (e.WithTemp > 0)
        {
            double Pct(long v) => 100.0 * v / e.WithTemp;
            Console.WriteLine($"    |airT - entT|: ==0: {e.DeltaExactZero * inv:F1} ({Pct(e.DeltaExactZero):F1}%), <0.001: {e.DeltaLt1e3 * inv:F1} ({Pct(e.DeltaLt1e3):F1}%), <0.01: {e.DeltaLt1e2 * inv:F1} ({Pct(e.DeltaLt1e2):F1}%), <0.1: {e.DeltaLt1e1 * inv:F1} ({Pct(e.DeltaLt1e1):F1}%), >=0.1: {e.DeltaGe1e1 * inv:F1} ({Pct(e.DeltaGe1e1):F1}%)");
        }
        Console.WriteLine($"    ShouldUpdateDamage after sweep: {e.QueuedDamageSum * inv:F1}/sweep; avg before Temp.Update: {(double)e.QueuedDamageBeforeTempSum / Math.Max(1, e.Sweeps * 20):F2} (raw sum={e.QueuedDamageBeforeTempSum})");
    }

    private static List<TileAtmosphere> CollectCluster(
        AtmosAccess access,
        Dictionary<Vector2i, TileAtmosphere> tiles,
        TileAtmosphere seed,
        int maxCount,
        HashSet<Vector2i> excluded)
    {
        var result = new List<TileAtmosphere>(maxCount);
        var visited = new HashSet<Vector2i>();
        var queue = new Queue<TileAtmosphere>();
        var seedIdx = access.GetIndices(seed);
        visited.Add(seedIdx);
        queue.Enqueue(seed);

        while (queue.Count > 0 && result.Count < maxCount)
        {
            var cur = queue.Dequeue();
            var idx = access.GetIndices(cur);
            if (excluded.Contains(idx))
                continue;
            var air = access.GetAir(cur);
            if (air == null || air.Immutable || access.IsSpace(cur))
                continue;
            result.Add(cur);
            var adj = access.GetAdjTiles(cur);
            for (var i = 0; i < adj.Length; i++)
            {
                var next = adj[i];
                if (next == null)
                    continue;
                var nIdx = access.GetIndices(next);
                if (visited.Add(nIdx))
                    queue.Enqueue(next);
            }
        }
        return result;
    }

    private static Vector2i SetupPressureAndBreach(
        IEntityManager entMan,
        AtmosphereSystem atmosSys,
        MapSystem mapSys,
        AtmosAccess access,
        EntityUid gridUid,
        GridAtmosphereComponent gridAtmos,
        GasTileOverlayComponent overlay,
        MapGridComponent gridComp,
        EntityUid? mapUid,
        HashSet<Vector2i> usedCoords)
    {
        var tiles = access.GetTiles(gridAtmos);
        var gridEnt = new Entity<GridAtmosphereComponent?, GasTileOverlayComponent?>(gridUid, gridAtmos, overlay);
        var mapEnt = mapUid != null ? new Entity<MapAtmosphereComponent?>(mapUid.Value, null) : (Entity<MapAtmosphereComponent?>?)null;

        // 1. High-pressure interior wave cluster (25 connected tiles).
        TileAtmosphere? bestSeed = null;
        var bestCluster = new List<TileAtmosphere>();
        foreach (var tile in tiles.Values.OrderBy(t => access.GetIndices(t).X).ThenBy(t => access.GetIndices(t).Y))
        {
            var air = access.GetAir(tile);
            if (air == null || air.Immutable || access.IsSpace(tile) || access.GetAdjBits(tile) != AtmosDirection.All)
                continue;
            var cluster = CollectCluster(access, tiles, tile, 25, usedCoords);
            if (cluster.Count >= 25)
            {
                bestSeed = tile;
                bestCluster = cluster;
                break;
            }
        }

        var seedPos = Vector2i.Zero;
        if (bestSeed != null)
        {
            seedPos = access.GetIndices(bestSeed);
            foreach (var tile in bestCluster)
            {
                var pos = access.GetIndices(tile);
                usedCoords.Add(pos);
                var mix = atmosSys.GetTileMixture(gridEnt, mapEnt, pos, excite: true);
                if (mix != null && !mix.Immutable)
                {
                    mix.AdjustMoles(Gas.Nitrogen, 400f);
                    mix.AdjustMoles(Gas.Oxygen, 100f);
                    mix.Temperature = 450f;
                }
            }
        }

        // 2. Hull breach: find up to 2 pressurized tiles adjacent to space (or separated by 1 wall/tile from space).
        var breached = new List<Vector2i>();
        var dirs = new[] { new Vector2i(0, 1), new Vector2i(0, -1), new Vector2i(1, 0), new Vector2i(-1, 0) };

        void TryBreach(Vector2i pos)
        {
            if (breached.Count >= 2 || breached.Contains(pos))
                return;
            // Remove any anchored airtight entities on the breach tile so it opens cleanly to space.
            foreach (var anchored in mapSys.GetAnchoredEntities(gridUid, gridComp, pos).ToArray())
            {
                if (entMan.HasComponent<AirtightComponent>(anchored))
                    entMan.DeleteEntity(anchored);
            }
            mapSys.SetTile(gridUid, gridComp, pos, Tile.Empty);
            breached.Add(pos);
            usedCoords.Add(pos);
        }

        // First try direct pressurized tiles with a Space neighbor.
        foreach (var tile in tiles.Values)
        {
            if (breached.Count >= 2)
                break;
            var air = access.GetAir(tile);
            if (air == null || air.Immutable || access.IsSpace(tile))
                continue;
            var pos = access.GetIndices(tile);
            foreach (var d in dirs)
            {
                if (tiles.TryGetValue(pos + d, out var nb) && access.IsSpace(nb))
                {
                    TryBreach(pos);
                    break;
                }
            }
        }

        // Fallback: find an exterior wall/blocked tile that sits between a pressurized tile and a Space tile.
        if (breached.Count < 2)
        {
            foreach (var tile in tiles.Values)
            {
                if (breached.Count >= 2)
                    break;
                if (access.IsSpace(tile) || access.IsMapAtmos(tile))
                    continue;
                var pos = access.GetIndices(tile);
                var touchesSpace = false;
                var touchesAir = false;
                foreach (var d in dirs)
                {
                    if (!tiles.TryGetValue(pos + d, out var nb))
                        continue;
                    if (access.IsSpace(nb))
                        touchesSpace = true;
                    else if (access.GetAir(nb) is { Immutable: false } nbAir && nbAir.TotalMoles > 10f)
                        touchesAir = true;
                }
                if (touchesSpace && touchesAir)
                    TryBreach(pos);
            }
        }

        Console.WriteLine($"  Setup: pressureCluster={bestCluster.Count} tiles (seed={seedPos}), breached={breached.Count} tiles [{string.Join(", ", breached)}]");
        return seedPos;
    }

    private static void SetupPlasmaFire(
        AtmosphereSystem atmosSys,
        AtmosAccess access,
        EntityUid gridUid,
        GridAtmosphereComponent gridAtmos,
        GasTileOverlayComponent overlay,
        EntityUid? mapUid,
        HashSet<Vector2i> usedCoords,
        Vector2i breachSeed)
    {
        var tiles = access.GetTiles(gridAtmos);
        var gridEnt = new Entity<GridAtmosphereComponent?, GasTileOverlayComponent?>(gridUid, gridAtmos, overlay);
        var mapEnt = mapUid != null ? new Entity<MapAtmosphereComponent?>(mapUid.Value, null) : (Entity<MapAtmosphereComponent?>?)null;

        var candidates = tiles.Values
            .Where(t =>
            {
                var air = access.GetAir(t);
                return air != null && !air.Immutable && !access.IsSpace(t) && !usedCoords.Contains(access.GetIndices(t));
            })
            .OrderByDescending(t =>
            {
                var p = access.GetIndices(t);
                return Math.Abs(p.X - breachSeed.X) + Math.Abs(p.Y - breachSeed.Y);
            });

        var cluster = new List<TileAtmosphere>();
        var seedPos = Vector2i.Zero;
        foreach (var tile in candidates)
        {
            var found = CollectCluster(access, tiles, tile, 20, usedCoords);
            if (found.Count >= 20)
            {
                cluster = found;
                seedPos = access.GetIndices(tile);
                break;
            }
        }

        var ignited = 0;
        for (var i = 0; i < cluster.Count; i++)
        {
            var pos = access.GetIndices(cluster[i]);
            usedCoords.Add(pos);
            var mix = atmosSys.GetTileMixture(gridEnt, mapEnt, pos, excite: true);
            if (mix != null && !mix.Immutable)
            {
                mix.AdjustMoles(Gas.Plasma, 80f);
                mix.AdjustMoles(Gas.Oxygen, 80f);
                mix.Temperature = 900f;
            }
            if (i < 4)
            {
                atmosSys.HotspotExpose((gridUid, gridAtmos), pos, 1000f, 50f);
                ignited++;
            }
        }

        Console.WriteLine($"  Setup: fireCluster={cluster.Count} tiles (seed={seedPos}), ignited={ignited}");
    }
}
