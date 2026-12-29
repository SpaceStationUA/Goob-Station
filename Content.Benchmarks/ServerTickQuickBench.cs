// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Stopwatch = System.Diagnostics.Stopwatch;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using Content.IntegrationTests;
using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Server.Decals;
using Content.Server.Medical.CrewMonitoring;
using Content.Server.Medical.SuitSensors;
using Content.Server.Mind;
using Content.Server.Power.EntitySystems;
using Content.Server.Radiation.Components;
using Content.Server.Radiation.Systems;
using Content.Server.Shadowkin;
using Content.Server.Turrets;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.EntitySystems;
using Content.Shared.Body.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Light.Components;
using Content.Shared.Radiation.Components;
using Content.Shared.Shadowkin;
using Content.Shared.Warps;
using Robust.Server.GameObjects;
using Robust.Shared;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;

namespace Content.Benchmarks;

/// <summary>
/// Reproducible local benchmark for Option 3 (server-only 1 Hz phase staggering + Top-20 targeted fixes).
/// Spawns production-like entity counts on a single tick so baseline 1 Hz systems collide,
/// then measures per-tick mean/p50/p95/p99/max and allocations across 120 ticks (6s @ 20 Hz).
/// </summary>
public static class ServerTickQuickBench
{
    private const int DefaultWarmupTicks = 40;
    private const int DefaultMeasureTicks = 120;
    private const int DefaultPlayerCount = 24;
    private const float DefaultDt = 0.05f;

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

    private static double TicksToUs(long ticks) => ticks * 1_000_000.0 / Stopwatch.Frequency;

    private static double Percentile(double[] sorted, double p)
    {
        if (sorted.Length == 0)
            return 0.0;

        var idx = (int) Math.Ceiling(p * sorted.Length) - 1;
        idx = Math.Clamp(idx, 0, sorted.Length - 1);
        return sorted[idx];
    }

    public static async Task RunAsync(string mapArg)
    {
#if !DEBUG
        ProgramShared.PathOffset = "";
#endif
        var mapPath = ResolveMapPath(mapArg);
        var warmupTicks = GetEnvInt("STAGGER_WARMUP", DefaultWarmupTicks);
        var measureTicks = GetEnvInt("STAGGER_ITERS", DefaultMeasureTicks);
        var playerCount = GetEnvInt("STAGGER_PLAYERS", DefaultPlayerCount);
        var dt = DefaultDt;

        PoolManager.Startup();
        try
        {
            var logOut = Environment.GetEnvironmentVariable("STAGGER_DEBUG") != null ? Console.Out : StreamWriter.Null;
            var pair = await PoolManager.GetServerClient(
                new PoolSettings { Connected = true, Dirty = true },
                testContext: new ExternalTestContext($"StaggerQuick_{mapArg}", logOut));
            try
            {
                var entMan = pair.Server.ResolveDependency<IEntityManager>();
                var timing = pair.Server.ResolveDependency<IGameTiming>();
                pair.Server.CfgMan.SetCVar(CVars.NetPVS, true);
                pair.Server.CfgMan.SetCVar(CVars.NetTickrate, 20);
                pair.Server.CfgMan.SetCVar(CVars.ThreadParallelCount, 0);
                pair.Server.ResolveDependency<IRobustRandom>().SetSeed(42);

                EntityUid mainGrid = default;
                EntityCoordinates[] spawns = Array.Empty<EntityCoordinates>();

                await pair.Server.WaitPost(() =>
                {
                    var path = new ResPath(mapPath);
                    var opts = DeserializationOptions.Default with { InitializeMaps = true };
                    if (!entMan.System<MapLoaderSystem>().TryLoadMap(path, out _, out _, opts))
                        throw new Exception($"Map load failed: {mapPath}");

                    // Find main grid with the most tiles.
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

                    spawns = entMan.AllComponentsList<WarpPointComponent>()
                        .Where(x => entMan.GetComponent<TransformComponent>(x.Uid).GridUid == mainGrid)
                        .OrderBy(x => x.Component.Location)
                        .Select(x => entMan.GetComponent<TransformComponent>(x.Uid).Coordinates)
                        .ToArray();

                    if (spawns.Length == 0)
                        spawns = new[] { new EntityCoordinates(mainGrid, Vector2.Zero) };
                });

                // Attach real client + dummy InGame sessions so Decal/GasTileOverlay do realistic work.
                await pair.Server.WaitPost(() =>
                {
                    var mind = pair.Server.System<MindSystem>();
                    var playerEntity = entMan.SpawnAttachedTo("MobHuman", spawns[0]);
                    mind.ControlMob(pair.Player!.UserId, playerEntity);
                });

                // Warm up initial chunk sync.
                await pair.RunTicksSync(10);

                var dummies = await pair.Server.AddDummySessions(Math.Max(0, playerCount - 1));
                var sessionInternal = typeof(ICommonSession).Assembly.GetType("Robust.Shared.Player.ICommonSessionInternal")!;
                var setStatus = sessionInternal.GetMethod("SetStatus")!;
                var decalOnStatus = typeof(DecalSystem).GetMethod("OnPlayerStatusChanged", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var gasOnStatus = typeof(GasTileOverlaySystem).GetMethod("OnPlayerStatusChanged", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var decalSysForStatus = entMan.System<DecalSystem>();
                var gasSysForStatus = entMan.System<GasTileOverlaySystem>();
                foreach (var session in dummies)
                {
                    setStatus.Invoke(session, new object[] { SessionStatus.InGame });
                    var args = new SessionStatusEventArgs(session, SessionStatus.Connected, SessionStatus.InGame);
                    decalOnStatus.Invoke(decalSysForStatus, new object?[] { null, args });
                    gasOnStatus.Invoke(gasSysForStatus, new object?[] { null, args });
                }

                // Spawn all benchmark entities in a single post so baseline 1 Hz systems align on the same tick.
                await pair.Server.WaitPost(() =>
                {
                    var mind = pair.Server.System<MindSystem>();
                    var solSys = entMan.System<SharedSolutionContainerSystem>();

                    for (var i = 0; i < dummies.Length; i++)
                    {
                        var uid = entMan.SpawnAttachedTo("MobHuman", spawns[(i + 1) % spawns.Length]);
                        mind.ControlMob(dummies[i].UserId, uid);
                    }

                    // Collect positions near bright station point lights for Shadowkin.
                    var lightCoords = new List<EntityCoordinates>();
                    var lightQuery = entMan.EntityQueryEnumerator<PointLightComponent, TransformComponent>();
                    while (lightQuery.MoveNext(out _, out var light, out var xform))
                    {
                        if (xform.GridUid == mainGrid && light.Enabled && light.Energy > 0.5f && light.Radius >= 3f)
                            lightCoords.Add(xform.Coordinates);
                    }

                    if (lightCoords.Count == 0)
                        lightCoords.AddRange(spawns);

                    // 120 humans (with small reagent in bloodstream so MetabolizerSystem runs TryMetabolize).
                    for (var i = 0; i < 120; i++)
                    {
                        var pos = spawns[i % spawns.Length];
                        var human = entMan.SpawnAttachedTo("MobHuman", pos);
                        if (entMan.TryGetComponent<BloodstreamComponent>(human, out var bs) &&
                            solSys.ResolveSolution(human, bs.BloodSolutionName, ref bs.BloodSolution, out var sol))
                        {
                            sol.AddReagent(new Content.Shared.Chemistry.Reagent.ReagentId("Water", null), 0.5f);
                        }
                    }

                    // 8 Shadowkin placed near lit rooms.
                    for (var i = 0; i < 8; i++)
                    {
                        var pos = lightCoords[(i * Math.Max(1, lightCoords.Count / 8)) % lightCoords.Count];
                        var kin = entMan.SpawnAttachedTo("MobShadowkin", pos);
                        if (entMan.TryGetComponent<ShadowkinComponent>(kin, out var sk))
                            sk.NextLightUpdate = timing.CurTime + TimeSpan.FromSeconds(1);
                    }

                    // 20 deployable turrets.
                    for (var i = 0; i < 20; i++)
                        entMan.SpawnAttachedTo("WeaponEnergyTurretSecurity", spawns[i % spawns.Length]);

                    // 100 extra idle guns.
                    for (var i = 0; i < 100; i++)
                        entMan.SpawnAttachedTo(i % 2 == 0 ? "WeaponLaserCarbine" : "WeaponPistolMk58", spawns[i % spawns.Length]);

                    // 150 unworn jumpsuits + active CrewMonitoringServer subscriber.
                    for (var i = 0; i < 150; i++)
                        entMan.SpawnAttachedTo("ClothingUniformJumpsuitColorGrey", spawns[i % spawns.Length]);

                    var serverEnt = entMan.SpawnAttachedTo("CrewMonitoringServer", spawns[0]);
                    var serverComp = entMan.GetComponent<CrewMonitoringServerComponent>(serverEnt);
                    var fakeConsole = entMan.SpawnAttachedTo(null, spawns[0]);
                    entMan.System<CrewMonitoringServerSystem>().AddSubscriber(serverComp, fakeConsole);

                    // 3 enabled radiation sources (plus ensure receivers exist).
                    for (var i = 0; i < 3; i++)
                    {
                        var radEnt = entMan.SpawnAttachedTo(null, spawns[(i * 3) % spawns.Length]);
                        var src = entMan.EnsureComponent<RadiationSourceComponent>(radEnt);
                        src.Enabled = true;
                        src.Intensity = 3f;
                    }
                });

                await pair.Server.WaitPost(() =>
                {
                    var metab = entMan.System<MetabolizerSystem>();
                    var resp = entMan.System<RespiratorSystem>();
                    var blood = entMan.System<BloodstreamSystem>();
                    var therm = entMan.System<ThermalRegulatorSystem>();
                    var shadow = entMan.System<ShadowkinLightSystem>();
                    var rad = entMan.System<RadiationSystem>();
                    var gun = entMan.System<GunSystem>();
                    var turret = entMan.System<DeployableTurretSystem>();
                    var suit = entMan.System<SuitSensorSystem>();
                    var decal = entMan.System<DecalSystem>();
                    var gas = entMan.System<GasTileOverlaySystem>();
                    var apc = entMan.System<ApcSystem>();

                    // Match update order (Metabolizer before Respirator).
                    var targets = new (string Name, bool IsHerd, Action<float> Step)[]
                    {
                        ("MetabolizerSystem", true, metab.Update),
                        ("RespiratorSystem", true, resp.Update),
                        ("BloodstreamSystem", true, blood.Update),
                        ("ThermalRegulatorSystem", true, therm.Update),
                        ("ShadowkinLightSystem", true, shadow.Update),
                        ("RadiationSystem", true, rad.Update),
                        ("GunSystem", false, gun.Update),
                        ("DeployableTurretSystem", false, turret.Update),
                        ("SuitSensorSystem", false, suit.Update),
                        ("DecalSystem", false, decal.Update),
                        ("GasTileOverlaySystem", false, gas.Update),
                        ("ApcSystem", false, apc.Update),
                    };

                    var samplesUs = new double[targets.Length][];
                    var allocBytes = new long[targets.Length];
                    var cpuMs = new double[targets.Length];
                    for (var i = 0; i < targets.Length; i++)
                        samplesUs[i] = new double[measureTicks];

                    var combinedUs = new double[measureTicks];
                    var herdUs = new double[measureTicks];
                    long combinedAlloc = 0;
                    double combinedCpuMs = 0;
                    double herdCpuMs = 0;
                    var proc = Process.GetCurrentProcess();

                    var origTick = timing.CurTick;

                    void StepTick(int sampleIdx)
                    {
                        timing.CurTick = new GameTick(timing.CurTick.Value + 1);
                        var tickSum = 0.0;
                        var tickHerd = 0.0;

                        for (var i = 0; i < targets.Length; i++)
                        {
                            var b0 = GC.GetAllocatedBytesForCurrentThread();
                            var cpu0 = proc.TotalProcessorTime;
                            var t0 = Stopwatch.GetTimestamp();
                            targets[i].Step(dt);
                            var us = TicksToUs(Stopwatch.GetTimestamp() - t0);
                            var cpu1 = proc.TotalProcessorTime;
                            var b1 = GC.GetAllocatedBytesForCurrentThread();

                            if (sampleIdx >= 0)
                            {
                                samplesUs[i][sampleIdx] = us;
                                allocBytes[i] += Math.Max(0, b1 - b0);
                                var cpu = (cpu1 - cpu0).TotalMilliseconds;
                                cpuMs[i] += cpu;
                                combinedCpuMs += cpu;
                                combinedAlloc += Math.Max(0, b1 - b0);
                                tickSum += us;
                                if (targets[i].IsHerd)
                                {
                                    tickHerd += us;
                                    herdCpuMs += cpu;
                                }
                            }
                        }

                        if (sampleIdx >= 0)
                        {
                            combinedUs[sampleIdx] = tickSum;
                            herdUs[sampleIdx] = tickHerd;
                        }
                    }

                    // Warmup (includes initial staggering drain ticks).
                    for (var w = 0; w < warmupTicks; w++)
                        StepTick(-1);

                    // Measured window (120 ticks = 6.0s @ 20 Hz).
                    var measuredWallStart = Stopwatch.GetTimestamp();
                    var measuredCpuStart = proc.TotalProcessorTime;
                    for (var t = 0; t < measureTicks; t++)
                        StepTick(t);
                    var measuredCpuMs = (proc.TotalProcessorTime - measuredCpuStart).TotalMilliseconds;
                    var measuredWallMs = TicksToUs(Stopwatch.GetTimestamp() - measuredWallStart) / 1000.0;

                    // Sub-run: RadiationSystem with 0 enabled sources (force gridcast each iteration).
                    var srcQuery = entMan.EntityQueryEnumerator<RadiationSourceComponent>();
                    while (srcQuery.MoveNext(out _, out var src))
                        src.Enabled = false;

                    var radZeroUs = new double[20];
                    long radZeroAlloc = 0;
                    var radDt = MathF.Max(rad.GridcastUpdateRate + 0.01f, 0.5f);
                    for (var i = 0; i < 5; i++)
                        rad.Update(radDt);
                    for (var i = 0; i < radZeroUs.Length; i++)
                    {
                        var b0 = GC.GetAllocatedBytesForCurrentThread();
                        var t0 = Stopwatch.GetTimestamp();
                        rad.Update(radDt);
                        radZeroUs[i] = TicksToUs(Stopwatch.GetTimestamp() - t0);
                        radZeroAlloc += Math.Max(0, GC.GetAllocatedBytesForCurrentThread() - b0);
                    }

                    var humanCount = entMan.Count<RespiratorComponent>();
                    var metabCount = entMan.Count<MetabolizerComponent>();
                    var bloodCount = entMan.Count<BloodstreamComponent>();
                    var gunCount = entMan.Count<Content.Shared.Weapons.Ranged.Components.GunComponent>();
                    var turretCount = entMan.Count<Content.Shared.Turrets.DeployableTurretComponent>();
                    var suitCount = entMan.Count<Content.Shared.Medical.SuitSensors.SuitSensorComponent>();
                    var apcCount = entMan.Count<Content.Server.Power.Components.ApcComponent>();
                    var recvCount = entMan.Count<RadiationReceiverComponent>();

                    Console.WriteLine($"=== ServerTickQuickBench ({mapArg}, players={playerCount}, warmup={warmupTicks}, iters={measureTicks}, dt={dt:F2}s) ===");
                    Console.WriteLine($"Counts: respirators={humanCount}, metabolizers={metabCount}, bloodstreams={bloodCount}, guns={gunCount}, turrets={turretCount}, suits={suitCount}, apcs={apcCount}, radReceivers={recvCount}");
                    Console.WriteLine();
                    Console.WriteLine($"{"System",-28} | {"mean us",9} | {"p50 us",9} | {"p95 us",9} | {"p99 us",9} | {"max us",9} | {"alloc B/t",10} | {"cpu ms/t",8}");
                    Console.WriteLine(new string('-', 109));

                    void PrintRow(string name, double[] arr, long totalAlloc, int count, double? totalCpuMs = null)
                    {
                        var sorted = (double[]) arr.Clone();
                        Array.Sort(sorted);
                        var mean = sorted.Average();
                        var cpuCol = totalCpuMs.HasValue ? $"{totalCpuMs.Value / count,8:F3}" : $"{"n/a",8}";
                        Console.WriteLine($"{name,-28} | {mean,9:F1} | {Percentile(sorted, 0.50),9:F1} | {Percentile(sorted, 0.95),9:F1} | {Percentile(sorted, 0.99),9:F1} | {sorted[^1],9:F1} | {(double) totalAlloc / count,10:F0} | {cpuCol}");
                    }

                    for (var i = 0; i < targets.Length; i++)
                        PrintRow(targets[i].Name, samplesUs[i], allocBytes[i], measureTicks, cpuMs[i]);

                    Console.WriteLine(new string('-', 109));
                    PrintRow("RadiationSystem (0-src gc)", radZeroUs, radZeroAlloc, radZeroUs.Length);
                    PrintRow("1Hz-HERD (6 systems)", herdUs, 0, measureTicks, herdCpuMs);
                    PrintRow("COMBINED (all 12)", combinedUs, combinedAlloc, measureTicks, combinedCpuMs);
                    Console.WriteLine($"Measured loop: wall {measuredWallMs / measureTicks:F3} ms/tick, process CPU {measuredCpuMs / measureTicks:F3} ms/tick, GC {combinedAlloc / measureTicks:F0} B/tick");

                    _ = origTick;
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
