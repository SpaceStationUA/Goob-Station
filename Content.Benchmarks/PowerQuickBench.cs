// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Content.IntegrationTests;
using Content.Server.Power;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Power.Pow3r;
using Content.Server.Singularity.Components;
using Content.Shared.CCVar;
using Content.Shared.Power.Components;
using Robust.Shared;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Random;
using Robust.Shared.Threading;
using Robust.Shared.Utility;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;

namespace Content.Benchmarks;

/// <summary>
/// Quick local PowerNet benchmark and phase profiler without BenchmarkDotNet.
/// Keeps Content.Server untouched so baseline measurements are authentic.
/// </summary>
public static class PowerQuickBench
{
    private const int DefaultIters = 400;
    private const int DefaultChurnIters = 200;
    private const int DefaultWarmup = 50;
    private const float DefaultDt = 0.05f;
    private const int ChangeSampleTicks = 20;

    private readonly struct LayerJob : IParallelRobustJob
    {
        public int BatchSize => 64;

        private readonly Action<PowerState.Network, PowerState, float> _updateNetwork;
        private readonly List<PowerState.Network> _networks;
        private readonly PowerState _state;
        private readonly float _frameTime;

        public LayerJob(
            Action<PowerState.Network, PowerState, float> updateNetwork,
            List<PowerState.Network> networks,
            PowerState state,
            float frameTime)
        {
            _updateNetwork = updateNetwork;
            _networks = networks;
            _state = state;
            _frameTime = frameTime;
        }

        public void Execute(int index)
        {
            _updateNetwork(_networks[index], _state, _frameTime);
        }
    }

    private sealed class ChurnState
    {
        public readonly (EntityUid Uid, ApcPowerReceiverComponent Comp, bool OrigDisabled)[] Receivers;
        public readonly (EntityUid Uid, PowerNetworkBatteryComponent Comp, bool OrigCanDischarge)[] Batteries;
        public readonly (EntityUid Uid, PowerSupplierComponent Comp, float OrigMaxSupply)[] Suppliers;
        public int Step;

        public ChurnState(IEntityManager entMan)
        {
            var metaQuery = entMan.GetEntityQuery<MetaDataComponent>();

            Receivers = entMan.AllComponentsList<ApcPowerReceiverComponent>()
                .Where(x => x.Component.NeedsPower
                            && (!metaQuery.TryGetComponent(x.Uid, out var meta) || !meta.EntityPaused))
                .OrderBy(x => x.Uid.Id)
                .Take(40)
                .Select(x => (x.Uid, x.Component, x.Component.PowerDisabled))
                .ToArray();

            var activeBats = entMan.AllComponentsList<PowerNetworkBatteryComponent>()
                .Where(x => x.Component.CurrentSupply > 0f || x.Component.CanDischarge)
                .OrderByDescending(x => x.Component.CurrentSupply > 0f ? 1 : 0)
                .ThenBy(x => x.Uid.Id)
                .Take(6)
                .ToArray();
            Batteries = activeBats
                .Select(x => (x.Uid, x.Component, x.Component.CanDischarge))
                .ToArray();

            Suppliers = entMan.AllComponentsList<PowerSupplierComponent>()
                .OrderBy(x => x.Uid.Id)
                .Take(4)
                .Select(x => (x.Uid, x.Component, x.Component.MaxSupply))
                .ToArray();
        }

        public void ApplyNext()
        {
            if (Receivers.Length > 0)
            {
                var window = Math.Min(10, Receivers.Length);
                var start = (Step * window) % Receivers.Length;
                for (var i = 0; i < window; i++)
                {
                    var idx = (start + i) % Receivers.Length;
                    var comp = Receivers[idx].Comp;
                    comp.PowerDisabled = !comp.PowerDisabled;
                }
            }

            if (Step % 10 == 0)
            {
                var phase = (Step / 10) % 2 == 0;
                var batCount = Math.Min(2, Batteries.Length);
                for (var i = 0; i < batCount; i++)
                {
                    Batteries[i].Comp.CanDischarge = !Batteries[i].Comp.CanDischarge;
                }

                for (var i = 0; i < Suppliers.Length; i++)
                {
                    var factor = phase ? 0.5f : 2.0f;
                    Suppliers[i].Comp.MaxSupply = Suppliers[i].OrigMaxSupply * factor;
                }
            }

            Step++;
        }

        public void Restore()
        {
            foreach (var r in Receivers)
                r.Comp.PowerDisabled = r.OrigDisabled;
            foreach (var b in Batteries)
                b.Comp.CanDischarge = b.OrigCanDischarge;
            foreach (var s in Suppliers)
                s.Comp.MaxSupply = s.OrigMaxSupply;
        }
    }

    private readonly struct ChangeTotals
    {
        public readonly double LoadsChanged;
        public readonly double ApcPoweredChanged;
        public readonly double ConsumersChanged;
        public readonly double BatChargeChanged;
        public readonly double BatSupplyTransitions;
        public readonly double SuppliesRamping;
        public readonly double BatteriesRamping;

        public ChangeTotals(
            double loadsChanged,
            double apcPoweredChanged,
            double consumersChanged,
            double batChargeChanged,
            double batSupplyTransitions,
            double suppliesRamping,
            double batteriesRamping)
        {
            LoadsChanged = loadsChanged;
            ApcPoweredChanged = apcPoweredChanged;
            ConsumersChanged = consumersChanged;
            BatChargeChanged = batChargeChanged;
            BatSupplyTransitions = batSupplyTransitions;
            SuppliesRamping = suppliesRamping;
            BatteriesRamping = batteriesRamping;
        }
    }

    private readonly record struct PhaseTotals(
        double Reconnect,
        double PreSync,
        double Solver,
        double PostSync,
        double UpdApc,
        double UpdConsumer,
        double UpdNetBat,
        double Sum);

    private readonly record struct CompareRow(
        string Label,
        double SteadyE2E,
        double Steady7Ph,
        double SteadySolver,
        double SteadyPrePost,
        double SteadyUpdApc,
        double SteadyAllocKb,
        double ChurnE2E,
        double Churn7Ph,
        double ChurnAllocKb,
        long ShadowMismatches,
        float ShadowMaxDiff,
        long Fallbacks);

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

    private static int GetStorageLength<T>(PowerState.GenIdStorage<T> storage)
    {
        var field = typeof(PowerState.GenIdStorage<T>).GetField("_storage", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var arr = (Array)field.GetValue(storage)!;
        return arr.Length;
    }

    private static double TicksToUs(long ticks) => ticks * 1_000_000.0 / Stopwatch.Frequency;

    public static async Task RunAsync(string mapArg)
    {
#if !DEBUG
        ProgramShared.PathOffset = "";
#endif
        var disableParallel = Environment.GetEnvironmentVariable("POWER_DISABLE_PARALLEL") == "1";
        var compare = Environment.GetEnvironmentVariable("POWER_COMPARE") == "1";
        var nativeModeEnv = Environment.GetEnvironmentVariable("POWER_NATIVE");
        var nativeMode = int.TryParse(nativeModeEnv, NumberStyles.Integer, CultureInfo.InvariantCulture, out var nm)
            ? nm
            : 0;
        var parallelEnv = Environment.GetEnvironmentVariable("POWER_PARALLEL");
        var threadParallel = int.TryParse(parallelEnv, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tp)
            ? tp
            : 0;

        var parLabel = parallelEnv != null ? $"0 base par={threadParallel}" : "0 base par";
        (int Mode, bool DisableParallel, string Label)[] modes = compare
            ? [
                (0, false, parLabel),
                (0, true, "0 base serial"),
                (3, false, "3 C# SoA+Dirty"),
                (2, false, "2 Blood SoA+Dirty"),
                (1, false, "1 Shadow"),
            ]
            : [(nativeMode, disableParallel, $"mode {nativeMode}")];

        PoolManager.Startup();
        try
        {
            var rows = new List<CompareRow>(modes.Length);
            foreach (var spec in modes)
            {
                // A new seeded map per backend resets battery charge, ramp state and device events.
                rows.Add(await RunSingleModeAsync(mapArg, compare, spec.Mode, spec.DisableParallel,
                    spec.Label, rows.Count == 0, parallelEnv, threadParallel));
            }

            if (compare)
                PrintCompareSummary(mapArg, rows);
        }
        finally
        {
            PoolManager.Shutdown();
        }
    }

    private static async Task<CompareRow> RunSingleModeAsync(
        string mapArg,
        bool compare,
        int nativeMode,
        bool disableParallel,
        string modeLabel,
        bool showHeader,
        string? parallelEnv,
        int threadParallel)
    {
        var mapPath = ResolveMapPath(mapArg);
        var iters = GetEnvInt("POWER_ITERS", DefaultIters);
        var churnIters = GetEnvInt("POWER_CHURN_ITERS", DefaultChurnIters);
        var warmup = GetEnvInt("POWER_WARMUP", DefaultWarmup);
        var dt = GetEnvFloat("POWER_DT", DefaultDt);
        var nativeLib = Environment.GetEnvironmentVariable("POWER_NATIVE_LIB")
                        ?? Environment.GetEnvironmentVariable("POWER_CORE_LIB")
                        ?? string.Empty;
        CompareRow result = default;
        var logOut = Environment.GetEnvironmentVariable("POWER_DEBUG") != null ? Console.Out : StreamWriter.Null;
        var pair = await PoolManager.GetServerClient(
            new PoolSettings { Dirty = true },
            testContext: new ExternalTestContext($"PowerQuick_m{nativeMode}", logOut));
        try
        {
            var entMan = pair.Server.ResolveDependency<IEntityManager>();
            if (parallelEnv != null)
                pair.Server.CfgMan.SetCVar(CVars.ThreadParallelCount, threadParallel);
            if (!compare && disableParallel)
                pair.Server.CfgMan.SetCVar(CCVars.DebugPow3rDisableParallel, true);
            if (!string.IsNullOrEmpty(nativeLib))
                pair.Server.CfgMan.SetCVar(PowerNativeCVars.PowerNativeLib, nativeLib);
            if (!compare && nativeMode != 0)
                pair.Server.CfgMan.SetCVar(PowerNativeCVars.PowerNative, nativeMode);
            pair.Server.ResolveDependency<IRobustRandom>().SetSeed(42);

            await pair.Server.WaitPost(() =>
            {
                var path = new ResPath(mapPath);
                var opts = DeserializationOptions.Default with { InitializeMaps = true };
                if (!entMan.System<MapLoaderSystem>().TryLoadMap(path, out _, out _, opts))
                    throw new Exception($"Map load failed: {mapPath}");
            });

            // 40 ticks at 20 Hz = 2 seconds, matching StationPowerTests.
            await pair.Server.WaitRunTicks(40);

            await pair.Server.WaitPost(() =>
            {
                var powerNetSys = entMan.System<PowerNetSystem>();
                var batterySys = entMan.System<BatterySystem>();
                var flags = BindingFlags.Instance | BindingFlags.NonPublic;

                var powerState = (PowerState)typeof(PowerNetSystem).GetField("_powerState", flags)!.GetValue(powerNetSys)!;
                var solverField = typeof(PowerNetSystem).GetField("_solver", flags)!;
                var parMan = (IParallelManager)typeof(PowerNetSystem).GetField("_parMan", flags)!.GetValue(powerNetSys)!;

                var reconnect = (Action)Delegate.CreateDelegate(
                    typeof(Action),
                    powerNetSys,
                    typeof(PowerNetSystem).GetMethod("ReconnectNetworks", flags)!);
                var updateApc = (Action<float>)Delegate.CreateDelegate(
                    typeof(Action<float>),
                    powerNetSys,
                    typeof(PowerNetSystem).GetMethod("UpdateApcPowerReceiver", flags)!);
                var updateConsumer = (Action)Delegate.CreateDelegate(
                    typeof(Action),
                    powerNetSys,
                    typeof(PowerNetSystem).GetMethod("UpdatePowerConsumer", flags)!);
                var updateNetBattery = (Action)Delegate.CreateDelegate(
                    typeof(Action),
                    powerNetSys,
                    typeof(PowerNetSystem).GetMethod("UpdateNetworkBattery", flags)!);
                var updateApcDirty = (Action<float>)Delegate.CreateDelegate(
                    typeof(Action<float>),
                    powerNetSys,
                    typeof(PowerNetSystem).GetMethod("UpdateApcPowerReceiverDirty", flags)!);
                var updateConsumerDirty = (Action)Delegate.CreateDelegate(
                    typeof(Action),
                    powerNetSys,
                    typeof(PowerNetSystem).GetMethod("UpdatePowerConsumerDirty", flags)!);
                var updateNetBatteryDirty = (Action)Delegate.CreateDelegate(
                    typeof(Action),
                    powerNetSys,
                    typeof(PowerNetSystem).GetMethod("UpdateNetworkBatteryDirty", flags)!);
                var tryRunBlood = (Func<float, bool>)Delegate.CreateDelegate(
                    typeof(Func<float, bool>),
                    powerNetSys,
                    typeof(PowerNetSystem).GetMethod("TryRunBloodSolver", flags)!);
                var runCSharpSoa = (Action<float>)Delegate.CreateDelegate(
                    typeof(Action<float>),
                    powerNetSys,
                    typeof(PowerNetSystem).GetMethod("RunCSharpSoATick", flags)!);
                var runShadow = (Action<float>)Delegate.CreateDelegate(
                    typeof(Action<float>),
                    powerNetSys,
                    typeof(PowerNetSystem).GetMethod("RunShadowTick", flags)!);

                var cutoverField = typeof(PowerNetSystem).GetField("_nativeCutoverTicks", flags)!;
                var csharpSoaField = typeof(PowerNetSystem).GetField("_csharpSoATicks", flags)!;
                var shadowChecksField = typeof(PowerNetSystem).GetField("_nativeShadowChecks", flags)!;
                var shadowMismatchField = typeof(PowerNetSystem).GetField("_nativeShadowMismatches", flags)!;
                var shadowMaxDiffField = typeof(PowerNetSystem).GetField("_nativeShadowMaxDiff", flags)!;
                var fallbacksField = typeof(PowerNetSystem).GetField("_nativeFallbacks", flags)!;
                var availableField = typeof(PowerNetSystem).GetField("_nativeAvailable", flags)!;
                var solverDisableParallelField = typeof(BatteryRampPegSolver).GetField("_disableParallel", flags)!;
                var clearLoadsAndSuppliesMethod = typeof(BatteryRampPegSolver).GetMethod("ClearLoadsAndSupplies", flags)!;
                var updateNetworkMethod = typeof(BatteryRampPegSolver).GetMethod("UpdateNetwork", flags)!;
                var updateBatteriesMethod = typeof(BatteryRampPegSolver).GetMethod("UpdateBatteries", flags)!;

                var stats = powerNetSys.GetStatistics();
                if (stats.CountNetworks == 0)
                    throw new Exception($"PowerState.Networks is empty after warmup on {mapPath}");

                CompareRow RunMode(int mode, bool modeDisableParallel, string label, bool printHeader)
                {
                    pair.Server.CfgMan.SetCVar(CCVars.DebugPow3rDisableParallel, modeDisableParallel);
                    pair.Server.CfgMan.SetCVar(PowerNativeCVars.PowerNative, mode);

                    // Re-fetch solver after toggling DebugPow3rDisableParallel because the CVar handler replaces it.
                    var solver = (BatteryRampPegSolver)solverField.GetValue(powerNetSys)!;
                    var solverDisableParallel = (bool)solverDisableParallelField.GetValue(solver)!;

                    Action<float> activeSolver = mode switch
                    {
                        1 => runShadow,
                        2 => dtArg =>
                        {
                            if (!tryRunBlood(dtArg))
                                throw new InvalidOperationException("Blood solver failed during 7-phase breakdown");
                        },
                        3 => runCSharpSoa,
                        _ => dtArg => solver.Tick(dtArg, powerState, parMan),
                    };
                    var activeUpdateApc = mode == 2 || mode == 3 ? updateApcDirty : updateApc;
                    var activeUpdateConsumer = mode == 2 || mode == 3 ? updateConsumerDirty : updateConsumer;
                    var activeUpdateNetBattery = mode == 2 || mode == 3 ? updateNetBatteryDirty : updateNetBattery;

                    var clearLoadsAndSupplies = (Action<PowerState>)Delegate.CreateDelegate(
                        typeof(Action<PowerState>),
                        solver,
                        clearLoadsAndSuppliesMethod);
                    var updateNetwork = (Action<PowerState.Network, PowerState, float>)Delegate.CreateDelegate(
                        typeof(Action<PowerState.Network, PowerState, float>),
                        solver,
                        updateNetworkMethod);
                    var updateBatteries = (Action<float, PowerState>)Delegate.CreateDelegate(
                        typeof(Action<float, PowerState>),
                        solver,
                        updateBatteriesMethod);

                    // Warm up steady-state ticks (also guarantees GroupedNets is populated).
                    for (var i = 0; i < warmup; i++)
                        powerNetSys.Update(dt);

                    if (mode == 2) powerNetSys.RunProbe(mapArg, false, () => {});
                    if (printHeader)
                    {
                        PrintHeaderAndStats(mapArg, mapPath, mode, threadParallel, modeDisableParallel, solverDisableParallel, dt, iters, churnIters, warmup, entMan, powerState, stats);
                    }
                    else
                    {
                        Console.WriteLine();
                        Console.WriteLine($"--- Mode: {label} (nativeMode={mode}, disableParallel={modeDisableParallel}, solver={solverDisableParallel}) ---");
                    }

                    var cut0 = (long)cutoverField.GetValue(powerNetSys)!;
                    var soa0 = (long)csharpSoaField.GetValue(powerNetSys)!;
                    var chk0 = (long)shadowChecksField.GetValue(powerNetSys)!;
                    var mis0 = (long)shadowMismatchField.GetValue(powerNetSys)!;
                    var fb0 = (long)fallbacksField.GetValue(powerNetSys)!;
                    var prevMaxDiff = (float)shadowMaxDiffField.GetValue(powerNetSys)!;
                    if (mode == 1)
                        shadowMaxDiffField.SetValue(powerNetSys, 0f);

                    // Scenario 1: Steady-state end-to-end.
                    var steadyGen0Before = GC.CollectionCount(0);
                    var steadyAllocBefore = GC.GetTotalAllocatedBytes(true);
                    var steadyT0 = Stopwatch.GetTimestamp();
                    for (var i = 0; i < iters; i++)
                        powerNetSys.Update(dt);
                    var steadyElapsedTicks = Stopwatch.GetTimestamp() - steadyT0;
                    var steadyAlloc = GC.GetTotalAllocatedBytes(true) - steadyAllocBefore;
                    var steadyGen0 = GC.CollectionCount(0) - steadyGen0Before;

                    var steadyUs = TicksToUs(steadyElapsedTicks) / iters;
                    var steadyAllocKb = steadyAlloc / 1024.0 / iters;
                    Console.WriteLine();
                    Console.WriteLine($"Steady EndToEnd: {steadyUs / 1000.0:F3} ms/tick ({steadyUs:F1} us/tick), alloc {steadyAllocKb:F2} KB/tick, gen0 {(double)steadyGen0 / iters:F3}");

                    // Scenario 2: Steady-state 7-phase breakdown.
                    var steadyPhases = PrintSevenPhaseBreakdown(
                        "Steady 7-Phase",
                        iters,
                        dt,
                        entMan,
                        reconnect,
                        activeSolver,
                        activeUpdateApc,
                        activeUpdateConsumer,
                        activeUpdateNetBattery,
                        churn: null);

                    // Scenario 2b: Baseline solver sub-phase & per-layer breakdown (only in mode 0).
                    if (mode == 0 && !compare)
                    {
                        PrintSolverSubPhases(
                            iters,
                            dt,
                            powerState,
                            parMan,
                            solverDisableParallel,
                            clearLoadsAndSupplies,
                            updateNetwork,
                            updateBatteries);
                    }

                    // Steady dynamic change counts.
                    var steadyChanges = SampleDynamicChanges(ChangeSampleTicks, dt, entMan, powerNetSys, powerState, batterySys, churn: null);
                    if (!compare || printHeader)
                        PrintChanges("Steady Dynamic Changes (avg/tick over 20 ticks)", steadyChanges);

                    // Scenario 3: Active churn / ramp / brownout.
                    double churnUs;
                    double churnAllocKb;
                    PhaseTotals churnPhases;
                    var churn = new ChurnState(entMan);
                    try
                    {
                        Console.WriteLine();
                        Console.WriteLine($"Churn targets: receivers={churn.Receivers.Length}, batteries={churn.Batteries.Length}, suppliers={churn.Suppliers.Length}");

                        for (var i = 0; i < 20; i++)
                        {
                            churn.ApplyNext();
                            powerNetSys.Update(dt);
                        }

                        if (mode == 2) powerNetSys.RunProbe(mapArg, true, churn.ApplyNext);
                        long churnTicks = 0;
                        var churnGen0Before = GC.CollectionCount(0);
                        var churnAllocBefore = GC.GetTotalAllocatedBytes(true);
                        for (var i = 0; i < churnIters; i++)
                        {
                            churn.ApplyNext();
                            var t0 = Stopwatch.GetTimestamp();
                            powerNetSys.Update(dt);
                            churnTicks += Stopwatch.GetTimestamp() - t0;
                        }
                        var churnAlloc = GC.GetTotalAllocatedBytes(true) - churnAllocBefore;
                        var churnGen0 = GC.CollectionCount(0) - churnGen0Before;

                        churnUs = TicksToUs(churnTicks) / churnIters;
                        churnAllocKb = churnAlloc / 1024.0 / churnIters;
                        Console.WriteLine($"Churn EndToEnd : {churnUs / 1000.0:F3} ms/tick ({churnUs:F1} us/tick), alloc {churnAllocKb:F2} KB/tick, gen0 {(double)churnGen0 / churnIters:F3}");

                        churnPhases = PrintSevenPhaseBreakdown(
                            "Churn 7-Phase",
                            churnIters,
                            dt,
                            entMan,
                            reconnect,
                            activeSolver,
                            activeUpdateApc,
                            activeUpdateConsumer,
                            activeUpdateNetBattery,
                            churn);

                        var churnChanges = SampleDynamicChanges(ChangeSampleTicks, dt, entMan, powerNetSys, powerState, batterySys, churn);
                        if (!compare || printHeader)
                            PrintChanges("Churn Dynamic Changes (avg/tick over 20 ticks)", churnChanges);
                    }
                    finally
                    {
                        churn.Restore();
                    }

                    var cutDelta = (long)cutoverField.GetValue(powerNetSys)! - cut0;
                    var soaDelta = (long)csharpSoaField.GetValue(powerNetSys)! - soa0;
                    var chkDelta = (long)shadowChecksField.GetValue(powerNetSys)! - chk0;
                    var misDelta = (long)shadowMismatchField.GetValue(powerNetSys)! - mis0;
                    var maxDiff = (float)shadowMaxDiffField.GetValue(powerNetSys)!;
                    var fbDelta = (long)fallbacksField.GetValue(powerNetSys)! - fb0;
                    var nativeLoaded = (bool)availableField.GetValue(powerNetSys)!;
                    var expectedTicks = iters + iters + ChangeSampleTicks + 20 + churnIters + churnIters + ChangeSampleTicks;

                    Console.WriteLine();
                    Console.WriteLine($"Backend: requested={mode}, nativeLoaded={nativeLoaded}, cutoverTicks={cutDelta}/{expectedTicks}, csharpSoATicks={soaDelta}/{expectedTicks}, shadowChecks={chkDelta}/{expectedTicks}, shadowMismatches={misDelta}, shadowMaxDiff={maxDiff:G6}, fallbacks={fbDelta}");

                    if (mode == 2 && (!nativeLoaded || fbDelta > 0 || cutDelta < expectedTicks))
                        throw new InvalidOperationException($"Blood cutover validation failed: loaded={nativeLoaded}, cutover={cutDelta}/{expectedTicks}, fallbacks={fbDelta}");
                    if (mode == 3 && soaDelta < expectedTicks)
                        throw new InvalidOperationException($"C# SoA validation failed: csharpSoATicks={soaDelta}/{expectedTicks}");
                    if (mode == 1 && (!nativeLoaded || chkDelta < expectedTicks || misDelta > 0))
                        throw new InvalidOperationException($"Shadow validation failed: loaded={nativeLoaded}, checks={chkDelta}/{expectedTicks}, mismatches={misDelta}, maxDiff={maxDiff:G6}");

                    if (mode != 1 && prevMaxDiff > maxDiff)
                        shadowMaxDiffField.SetValue(powerNetSys, prevMaxDiff);

                    return new CompareRow(
                        label,
                        steadyUs,
                        steadyPhases.Sum,
                        steadyPhases.Solver,
                        steadyPhases.PreSync + steadyPhases.PostSync,
                        steadyPhases.UpdApc,
                        steadyAllocKb,
                        churnUs,
                        churnPhases.Sum,
                        churnAllocKb,
                        misDelta,
                        maxDiff,
                        fbDelta);
                }

                result = RunMode(nativeMode, disableParallel, modeLabel, showHeader);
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
        return result;
    }

    private static void PrintHeaderAndStats(
        string mapArg,
        string mapPath,
        int nativeMode,
        int threadParallel,
        bool disableParallel,
        bool solverDisableParallel,
        float dt,
        int iters,
        int churnIters,
        int warmup,
        IEntityManager entMan,
        PowerState powerState,
        PowerStatistics stats)
    {
        Console.WriteLine($"=== PowerQuickBench: map={mapArg} ({mapPath}) ===");
        Console.WriteLine($"Config: nativeMode={nativeMode}, threadParallel={threadParallel}, disableParallel={disableParallel} (solver={solverDisableParallel}), dt={dt:F4}s, iters={iters}, churnIters={churnIters}, warmup={warmup}");
        Console.WriteLine($"PowerState: nets={stats.CountNetworks}/{GetStorageLength(powerState.Networks)}, loads={stats.CountLoads}/{GetStorageLength(powerState.Loads)}, supplies={stats.CountSupplies}/{GetStorageLength(powerState.Supplies)}, batteries={stats.CountBatteries}/{GetStorageLength(powerState.Batteries)}");

        var grouped = powerState.GroupedNets;
        if (grouped != null)
        {
            Console.WriteLine($"GroupedNets: {grouped.Count} layers");
            for (var i = 0; i < grouped.Count; i++)
            {
                var layer = grouped[i];
                var nonEmpty = 0;
                var loads = 0;
                var supplies = 0;
                var batLoads = 0;
                var batSupplies = 0;
                foreach (var net in layer)
                {
                    if (net.Loads.Count > 0 || net.Supplies.Count > 0 || net.BatteryLoads.Count > 0 || net.BatterySupplies.Count > 0)
                        nonEmpty++;
                    loads += net.Loads.Count;
                    supplies += net.Supplies.Count;
                    batLoads += net.BatteryLoads.Count;
                    batSupplies += net.BatterySupplies.Count;
                }
                Console.WriteLine($"  layer {i}: nets={layer.Count} (nonEmpty={nonEmpty}), loads={loads}, supplies={supplies}, batLoads={batLoads}, batSupplies={batSupplies}");
            }
        }

        var apcReceivers = entMan.Count<ApcPowerReceiverComponent>();
        var apcBatReceivers = entMan.Count<ApcPowerReceiverBatteryComponent>();
        var powerConsumers = entMan.Count<PowerConsumerComponent>();
        var powerSuppliers = entMan.Count<PowerSupplierComponent>();
        var netBats = entMan.Count<PowerNetworkBatteryComponent>();
        var radCollectors = entMan.Count<RadiationCollectorComponent>();

        var netBatPlusBat = 0;
        var batQuery = entMan.EntityQueryEnumerator<PowerNetworkBatteryComponent, BatteryComponent>();
        while (batQuery.MoveNext(out _, out _, out _))
            netBatPlusBat++;

        Console.WriteLine($"ECS Counts: ApcPowerReceiver={apcReceivers}, ApcPowerReceiverBattery={apcBatReceivers}, PowerConsumer={powerConsumers}, PowerSupplier={powerSuppliers}, PowerNetworkBattery={netBats}, PowerNetworkBattery+Battery={netBatPlusBat}, RadiationCollector={radCollectors}");
    }

    private static void PrintCompareSummary(string mapArg, List<CompareRow> rows)
    {
        var baseSteady = rows[0].SteadyE2E;
        var baseChurn = rows[0].ChurnE2E;
        Console.WriteLine();
        Console.WriteLine($"=== Same-Process Summary ({mapArg}) ===");
        Console.WriteLine($"{"Mode",-18} | {"Stdy E2E",9} | {"Stdy Sol",9} | {"Pre+Post",9} | {"UpdApc",8} | {"Stdy KB",7} | {"Chrn E2E",9} | {"Chrn 7Ph",9} | {"Speedup (Stdy/Chrn)",19}");
        Console.WriteLine(new string('-', 121));
        foreach (var r in rows)
        {
            var spStdy = baseSteady / r.SteadyE2E;
            var spChrn = baseChurn / r.ChurnE2E;
            Console.WriteLine($"{r.Label,-18} | {r.SteadyE2E,6:F1} us | {r.SteadySolver,6:F1} us | {r.SteadyPrePost,6:F1} us | {r.SteadyUpdApc,5:F1} us | {r.SteadyAllocKb,7:F2} | {r.ChurnE2E,6:F1} us | {r.Churn7Ph,6:F1} us | {spStdy,7:F2}x / {spChrn,6:F2}x");
        }
        var shadow = rows.LastOrDefault(r => r.Label.StartsWith("1 Shadow", StringComparison.Ordinal));
        if (shadow.Label != null)
            Console.WriteLine($"Shadow parity: mismatches={shadow.ShadowMismatches}, maxDiff={shadow.ShadowMaxDiff:G6}, fallbacks={shadow.Fallbacks}");
    }

    private static PhaseTotals PrintSevenPhaseBreakdown(
        string label,
        int iters,
        float dt,
        IEntityManager entMan,
        Action reconnect,
        Action<float> runSolver,
        Action<float> updateApc,
        Action updateConsumer,
        Action updateNetBattery,
        ChurnState? churn)
    {
        long tReconnect = 0, tPreSync = 0, tSolver = 0, tPostSync = 0, tApc = 0, tConsumer = 0, tNetBat = 0;
        var preEv = new NetworkBatteryPreSync();
        var postEv = new NetworkBatteryPostSync();

        for (var i = 0; i < iters; i++)
        {
            churn?.ApplyNext();

            var a = Stopwatch.GetTimestamp();
            reconnect();
            var b = Stopwatch.GetTimestamp();
            entMan.EventBus.RaiseEvent(EventSource.Local, preEv);
            var c = Stopwatch.GetTimestamp();
            runSolver(dt);
            var d = Stopwatch.GetTimestamp();
            entMan.EventBus.RaiseEvent(EventSource.Local, postEv);
            var e = Stopwatch.GetTimestamp();
            updateApc(dt);
            var f = Stopwatch.GetTimestamp();
            updateConsumer();
            var g = Stopwatch.GetTimestamp();
            updateNetBattery();
            var h = Stopwatch.GetTimestamp();

            tReconnect += b - a;
            tPreSync += c - b;
            tSolver += d - c;
            tPostSync += e - d;
            tApc += f - e;
            tConsumer += g - f;
            tNetBat += h - g;
        }

        var sum = tReconnect + tPreSync + tSolver + tPostSync + tApc + tConsumer + tNetBat;
        double Us(long t) => TicksToUs(t) / iters;
        double Pct(long t) => sum > 0 ? 100.0 * t / sum : 0.0;

        Console.WriteLine();
        Console.WriteLine($"{label} (Sum7Phases={Us(sum) / 1000.0:F3} ms/tick, {Us(sum):F1} us/tick):");
        Console.WriteLine($"  1. ReconnectNetworks     : {Us(tReconnect),7:F1} us/tick ({Pct(tReconnect),5:F1}%)");
        Console.WriteLine($"  2. PreSync               : {Us(tPreSync),7:F1} us/tick ({Pct(tPreSync),5:F1}%)");
        Console.WriteLine($"  3. SolverTick            : {Us(tSolver),7:F1} us/tick ({Pct(tSolver),5:F1}%)");
        Console.WriteLine($"  4. PostSync              : {Us(tPostSync),7:F1} us/tick ({Pct(tPostSync),5:F1}%)");
        Console.WriteLine($"  5. UpdateApcPowerReceiver: {Us(tApc),7:F1} us/tick ({Pct(tApc),5:F1}%)");
        Console.WriteLine($"  6. UpdatePowerConsumer   : {Us(tConsumer),7:F1} us/tick ({Pct(tConsumer),5:F1}%)");
        Console.WriteLine($"  7. UpdateNetworkBattery  : {Us(tNetBat),7:F1} us/tick ({Pct(tNetBat),5:F1}%)");

        return new PhaseTotals(
            Us(tReconnect),
            Us(tPreSync),
            Us(tSolver),
            Us(tPostSync),
            Us(tApc),
            Us(tConsumer),
            Us(tNetBat),
            Us(sum));
    }

    private static void PrintSolverSubPhases(
        int iters,
        float dt,
        PowerState powerState,
        IParallelManager parMan,
        bool disableParallel,
        Action<PowerState> clearLoadsAndSupplies,
        Action<PowerState.Network, PowerState, float> updateNetwork,
        Action<float, PowerState> updateBatteries)
    {
        var grouped = powerState.GroupedNets!;
        var layerTicks = new long[grouped.Count];
        long tClearLS = 0, tBatteries = 0, tRamp = 0;

        for (var i = 0; i < iters; i++)
        {
            var a = Stopwatch.GetTimestamp();
            clearLoadsAndSupplies(powerState);
            var b = Stopwatch.GetTimestamp();
            tClearLS += b - a;

            for (var g = 0; g < grouped.Count; g++)
            {
                var layer = grouped[g];
                var job = new LayerJob(updateNetwork, layer, powerState, dt);
                var l0 = Stopwatch.GetTimestamp();
                if (disableParallel)
                    parMan.ProcessSerialNow(job, layer.Count);
                else
                    parMan.ProcessNow(job, layer.Count);
                layerTicks[g] += Stopwatch.GetTimestamp() - l0;
            }

            var c = Stopwatch.GetTimestamp();
            updateBatteries(dt, powerState);
            var d = Stopwatch.GetTimestamp();
            PowerSolverShared.UpdateSupplyRampPositions(dt, powerState);
            var e = Stopwatch.GetTimestamp();

            tBatteries += d - c;
            tRamp += e - d;
        }

        var sum = tClearLS + tBatteries + tRamp;
        for (var g = 0; g < layerTicks.Length; g++)
            sum += layerTicks[g];

        double Us(long t) => TicksToUs(t) / iters;
        double Pct(long t) => sum > 0 ? 100.0 * t / sum : 0.0;

        Console.WriteLine();
        Console.WriteLine($"Steady Solver Sub-Phases (Sum={Us(sum):F1} us/tick):");
        Console.WriteLine($"  ClearLoadsAndSupplies    : {Us(tClearLS),7:F1} us/tick ({Pct(tClearLS),5:F1}%)");
        for (var g = 0; g < layerTicks.Length; g++)
            Console.WriteLine($"  Layer {g} (nets={grouped[g].Count,4})      : {Us(layerTicks[g]),7:F1} us/tick ({Pct(layerTicks[g]),5:F1}%)");
        Console.WriteLine($"  UpdateBatteries          : {Us(tBatteries),7:F1} us/tick ({Pct(tBatteries),5:F1}%)");
        Console.WriteLine($"  UpdateSupplyRampPositions: {Us(tRamp),7:F1} us/tick ({Pct(tRamp),5:F1}%)");
    }

    private static ChangeTotals SampleDynamicChanges(
        int ticks,
        float dt,
        IEntityManager entMan,
        PowerNetSystem powerNetSys,
        PowerState powerState,
        BatterySystem batterySys,
        ChurnState? churn)
    {
        var loads = powerState.Loads.Values.ToArray();
        var supplies = powerState.Supplies.Values.ToArray();
        var batteries = powerState.Batteries.Values.ToArray();
        var apcs = entMan.AllComponentsList<ApcPowerReceiverComponent>().ToArray();
        var consumers = entMan.AllComponentsList<PowerConsumerComponent>().ToArray();
        var netBats = new List<(EntityUid Uid, PowerNetworkBatteryComponent NetBat, BatteryComponent? Bat)>();
        var batQuery = entMan.GetEntityQuery<BatteryComponent>();
        foreach (var entry in entMan.AllComponentsList<PowerNetworkBatteryComponent>())
        {
            batQuery.TryGetComponent(entry.Uid, out var bat);
            netBats.Add((entry.Uid, entry.Component, bat));
        }

        var prevLoadRecv = new float[loads.Length];
        var prevApcPowered = new bool[apcs.Length];
        var prevConsumerLast = new float[consumers.Length];
        var prevBatCharge = new float[netBats.Count];
        var prevBatLastSupply = new float[netBats.Count];

        long loadsChanged = 0, apcChanged = 0, consumersChanged = 0, batChargeChanged = 0, batSupplyTransitions = 0, suppliesRamping = 0, batteriesRamping = 0;

        for (var t = 0; t < ticks; t++)
        {
            churn?.ApplyNext();

            for (var i = 0; i < loads.Length; i++)
                prevLoadRecv[i] = loads[i].ReceivingPower;
            for (var i = 0; i < apcs.Length; i++)
                prevApcPowered[i] = apcs[i].Component.Powered;
            for (var i = 0; i < consumers.Length; i++)
                prevConsumerLast[i] = consumers[i].Component.LastReceived;
            for (var i = 0; i < netBats.Count; i++)
            {
                var entry = netBats[i];
                prevBatCharge[i] = entry.Bat != null ? batterySys.GetCharge((entry.Uid, entry.Bat)) : 0f;
                prevBatLastSupply[i] = entry.NetBat.LastSupply;
            }

            powerNetSys.Update(dt);

            for (var i = 0; i < loads.Length; i++)
            {
                if (loads[i].ReceivingPower != prevLoadRecv[i])
                    loadsChanged++;
            }
            for (var i = 0; i < apcs.Length; i++)
            {
                if (apcs[i].Component.Powered != prevApcPowered[i])
                    apcChanged++;
            }
            for (var i = 0; i < consumers.Length; i++)
            {
                var c = consumers[i].Component;
                if (!MathHelper.CloseToPercent(prevConsumerLast[i], c.NetworkLoad.ReceivingPower))
                    consumersChanged++;
            }
            for (var i = 0; i < netBats.Count; i++)
            {
                var entry = netBats[i];
                if (entry.Bat != null)
                {
                    var curCharge = batterySys.GetCharge((entry.Uid, entry.Bat));
                    if (curCharge != prevBatCharge[i])
                        batChargeChanged++;
                }
                var lastSupply = prevBatLastSupply[i];
                var curSupply = entry.NetBat.CurrentSupply;
                if ((lastSupply == 0f && curSupply != 0f) || (lastSupply > 0f && curSupply == 0f))
                    batSupplyTransitions++;
            }
            for (var i = 0; i < supplies.Length; i++)
            {
                var s = supplies[i];
                if (!s.Paused && s.Enabled && Math.Abs(s.SupplyRampTarget - s.SupplyRampPosition) > 0.001f)
                    suppliesRamping++;
            }
            for (var i = 0; i < batteries.Length; i++)
            {
                var b = batteries[i];
                if (!b.Paused && b.Enabled && Math.Abs(b.SupplyRampTarget - b.SupplyRampPosition) > 0.001f)
                    batteriesRamping++;
            }
        }

        return new ChangeTotals(
            (double)loadsChanged / ticks,
            (double)apcChanged / ticks,
            (double)consumersChanged / ticks,
            (double)batChargeChanged / ticks,
            (double)batSupplyTransitions / ticks,
            (double)suppliesRamping / ticks,
            (double)batteriesRamping / ticks);
    }

    private static void PrintChanges(string label, ChangeTotals c)
    {
        Console.WriteLine();
        Console.WriteLine($"{label}:");
        Console.WriteLine($"  Loads ReceivingPower chg : {c.LoadsChanged:F2}");
        Console.WriteLine($"  ApcReceiver Powered chg  : {c.ApcPoweredChanged:F2}");
        Console.WriteLine($"  PowerConsumer recv chg   : {c.ConsumersChanged:F2}");
        Console.WriteLine($"  Battery charge chg       : {c.BatChargeChanged:F2}");
        Console.WriteLine($"  NetBattery 0<->+ trans   : {c.BatSupplyTransitions:F2}");
        Console.WriteLine($"  Supplies ramping (>1e-3) : {c.SuppliesRamping:F2}");
        Console.WriteLine($"  Batteries ramping (>1e-3): {c.BatteriesRamping:F2}");
    }
}
