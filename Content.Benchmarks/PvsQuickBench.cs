// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Content.IntegrationTests;
using Content.IntegrationTests.Pair;
using Content.Server.Mind;
using Content.Server.Power;
using Content.Server.Atmos;
using Content.Server.NPC.Pathfinding;
using Robust.Server.Physics;
using Content.Shared.Warps;
using Robust.Server.GameStates;
using Robust.Shared;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Random;
using Robust.Shared.Utility;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;

namespace Content.Benchmarks;

/// <summary>
/// Quick local PVS benchmark without BenchmarkDotNet.
/// Compares a static PVS tick with a tick where every station transform is dirtied,
/// so that content GetState handlers and state allocation are exercised.
/// Dummy sessions still skip serialization and zstd compression (engine code is untouched).
/// </summary>
public static class PvsQuickBench
{
    private enum ProbeUi : byte
    {
        Test,
    }

    private static readonly string Map = $"Maps/_Goobstation/{Environment.GetEnvironmentVariable("ROUND_MAP")}.yml";
    private const int ShuffleTicks = 10;
    private const int StaticIterations = 30;
    private const int DirtyIterations = 20;

    public static async Task RunAsync(int playerCount)
    {
#if !DEBUG
        // Launched via `dotnet run --project Content.Benchmarks`, cwd is bin/Content.Benchmarks.
        ProgramShared.PathOffset = "";
#endif
        Console.WriteLine("WholeStartup " + Map);
        var diagnostic = new Thread(() =>
        {
            while (true)
            {
                Thread.Sleep(15000);
                ThreadPool.GetAvailableThreads(out var available, out _);
                ThreadPool.GetMaxThreads(out var max, out _);
                Console.WriteLine($"ProbeProgress {DateTime.UtcNow:HH:mm:ss} active={RunnerProbe.Active} last={RunnerProbe.Last} ticks={RunnerProbe.Times.Count} pool={available}/{max} queued={ThreadPool.PendingWorkItemCount}");
                Console.Out.Flush();
            }
        }) { IsBackground = true };
        diagnostic.Start();
        PoolManager.Startup();

        var logOut = Environment.GetEnvironmentVariable("PVS_NATIVE_DEBUG") != null ? Console.Out : StreamWriter.Null;
        var pair = await PoolManager.GetServerClient(new PoolSettings { DummyTicker = true, Dirty = true, Connected = false }, testContext: new ExternalTestContext("PvsQuick", logOut));
        try
        {
            var entMan = pair.Server.ResolveDependency<IEntityManager>();
            pair.Server.CfgMan.SetCVar(CVars.NetPVS, true);
            var cfg = pair.Server.CfgMan;
            cfg.SetCVar(CVars.GameAutoPauseEmpty, false);
            cfg.SetCVar(CVars.NetTickrate, int.Parse(Environment.GetEnvironmentVariable("ROUND_HZ")!));
            cfg.SetCVar(CVars.TargetMinimumTickrate, 20);
            cfg.SetCVar(PhysicsNativeCVars.NativeLib, Environment.GetEnvironmentVariable("PHYSICS_CORE_LIB")!);
            cfg.SetCVar(PhysicsNativeCVars.BroadphaseNative, 2);
            cfg.SetCVar(PhysicsNativeCVars.SolverNative, 2);
            cfg.SetCVar(PathfindingNativeCVars.PathNativeLib, Environment.GetEnvironmentVariable("PATH_CORE_LIB")!);
            cfg.SetCVar(PathfindingNativeCVars.PathNative, 2);
            cfg.SetCVar(Content.Goobstation.Common.CCVar.GoobCVars.DisablePathfinding, false);
            cfg.SetCVar(AtmosNativeCVars.AtmosNativeLib, Environment.GetEnvironmentVariable("ATMOS_CORE_LIB")!);
            cfg.SetCVar(AtmosNativeCVars.AtmosNative, 2);
            cfg.SetCVar(PowerNativeCVars.PowerNativeLib, Environment.GetEnvironmentVariable("POWER_CORE_LIB")!);
            cfg.SetCVar(PowerNativeCVars.PowerNative, 2);
            var parallelEnv = Environment.GetEnvironmentVariable("PVS_PARALLEL");
            pair.Server.CfgMan.SetCVar(CVars.ThreadParallelCount, parallelEnv != null ? int.Parse(parallelEnv) : 0);
            pair.Server.CfgMan.SetCVar(CVars.NetPvsAsync, false);
            var nativeModeEnv = Environment.GetEnvironmentVariable("PVS_NATIVE");
            var nativeMode = string.IsNullOrEmpty(nativeModeEnv) ? 0 : int.Parse(nativeModeEnv);
            if (!string.IsNullOrEmpty(nativeModeEnv))
            {
                pair.Server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNative, nativeMode);
                var lib = Environment.GetEnvironmentVariable("PVS_NATIVE_LIB") ?? Environment.GetEnvironmentVariable("PVS_CORE_LIB");
                if (!string.IsNullOrEmpty(lib))
                    pair.Server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNativeLib, lib);
            }
            var csharpShared = Environment.GetEnvironmentVariable("PVS_CSHARP_SHARED") == "1";
            if (csharpShared)
                pair.Server.CfgMan.SetCVar(PvsNativeCVars.NetPvsCSharpSharedCache, true);
            var benchSerialize = Environment.GetEnvironmentVariable("PVS_BENCH_SERIALIZE") == "1";
            var nativeWireEnv = Environment.GetEnvironmentVariable("PVS_NATIVE_WIRE");
            var nativeWire = string.IsNullOrEmpty(nativeWireEnv) || nativeWireEnv != "0";
            if (!string.IsNullOrEmpty(nativeWireEnv))
                pair.Server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNativeWire, nativeWire);
            var transformSys = entMan.System<SharedTransformSystem>();
            pair.Server.ResolveDependency<IRobustRandom>().SetSeed(42);

            await pair.Server.WaitPost(() =>
            {
                var path = new ResPath(Map);
                var opts = DeserializationOptions.Default with { InitializeMaps = true };
                if (!entMan.System<MapLoaderSystem>().TryLoadMap(path, out _, out _, opts))
                    throw new Exception("Map load failed");
            });

            Console.WriteLine("WholeLoaded " + entMan.EntityCount);
            var spawns = entMan.AllComponentsList<WarpPointComponent>()
                .OrderBy(x => x.Component.Location)
                .Select(x => entMan.GetComponent<TransformComponent>(x.Uid).Coordinates)
                .ToArray();

            var players = await pair.Server.AddDummySessions(playerCount);
            // The whole game needs all session systems, including the gas overlay, to observe InGame.
            await pair.Server.WaitPost(() =>
            {
                var mind = pair.Server.System<MindSystem>();
                for (var i = 0; i < playerCount; i++)
                {
                    var pos = spawns[i % spawns.Length];
                    var uid = entMan.SpawnEntity("MobHuman", pos);
                    pair.Server.ConsoleHost.ExecuteCommand($"setoutfit {entMan.GetNetEntity(uid)} CaptainGear");
                    var player = players[i];
                    mind.ControlMob(player.UserId, uid);
                    if (player.Status == SessionStatus.Connected)
                        pair.Server.PlayerMan.JoinGame(player);
                    if (player.Status != SessionStatus.InGame || player.AttachedEntity != uid)
                        throw new InvalidOperationException("Dummy session failed to join its assigned body");
                }
            });

            if (Environment.GetEnvironmentVariable("PVS_NATIVE_EXPAND") != null)
            {
                await pair.Server.WaitPost(() =>
                {
                    var user = entMan.EnsureComponent<UserInterfaceUserComponent>(players[0].AttachedEntity!.Value);
                    var target = entMan.SpawnEntity("MobHuman", spawns[^1]);
                    entMan.EnsureComponent<UserInterfaceComponent>(target);
                    user.OpenInterfaces[target] = new List<Enum> { ProbeUi.Test };
                });
            }

            if (Environment.GetEnvironmentVariable("PVS_NATIVE_OVERRIDES") != null)
            {
                await pair.Server.WaitPost(() =>
                {
                    var pvsOverride = pair.Server.System<PvsOverrideSystem>();
                    var far = spawns[^1];
                    var globalRoot = entMan.SpawnEntity("MobHuman", far);
                    transformSys.SetParent(entMan.SpawnEntity("MobHuman", far), globalRoot);
                    pvsOverride.AddGlobalOverride(globalRoot);

                    var forceRoot = entMan.SpawnEntity("MobHuman", far);
                    transformSys.SetParent(entMan.SpawnEntity("MobHuman", far), forceRoot);
                    pvsOverride.AddForceSend(forceRoot);

                    var sessionRoot = entMan.SpawnEntity("MobHuman", far);
                    transformSys.SetParent(entMan.SpawnEntity("MobHuman", far), sessionRoot);
                    pvsOverride.AddSessionOverride(sessionRoot, players[1]);

                    var sessionForceRoot = entMan.SpawnEntity("MobHuman", far);
                    var sessionForceChild = entMan.SpawnEntity("MobHuman", far);
                    transformSys.SetParent(sessionForceChild, sessionForceRoot);
                    pvsOverride.AddForceSend(sessionForceChild, players[2]);
                });
            }

            // Spread players around the map a bit.
            var rng = new Random(42);
            for (var i = 0; i < ShuffleTicks; i++)
            {
                pair.Server.PvsTick(players);

                var ents = players.Select(x => x.AttachedEntity!.Value).ToArray();
                var locations = ents.Select(x => entMan.GetComponent<TransformComponent>(x).Coordinates).ToArray();
                var n = locations.Length;
                while (n > 1)
                {
                    n -= 1;
                    var k = rng.Next(n + 1);
                    (locations[k], locations[n]) = (locations[n], locations[k]);
                }

                await pair.Server.WaitPost(() =>
                {
                    for (var i = 0; i < playerCount; i++)
                        transformSys.SetCoordinates(ents[i], locations[i]);
                });
            }

            pair.Server.PvsTick(players);
            pair.Server.PvsTick(players);

            var dirtyTargets = entMan.AllComponentsList<TransformComponent>()
                .Where(t => t.Component.MapID != MapId.Nullspace
                            && !entMan.HasComponent<MapComponent>(t.Uid)
                            && !entMan.HasComponent<MapGridComponent>(t.Uid))
                .Select(t => (Uid: t.Uid, Comp: t.Component))
                .ToArray();

            var staticIterations = StaticIterations;
            var dirtyIterations = DirtyIterations;
            if (int.TryParse(Environment.GetEnvironmentVariable("PVS_ITERS"), out var iterOverride) && iterOverride > 0)
            {
                staticIterations = iterOverride;
                dirtyIterations = iterOverride;
            }

            if (int.TryParse(Environment.GetEnvironmentVariable("PVS_TRACE_DELAY_MS"), out var traceDelay) && traceDelay > 0)
            {
                Console.WriteLine($"PVS_TRACE_READY pid={Environment.ProcessId}");
                Console.Out.Flush();
                Thread.Sleep(traceDelay);
            }

            var pvsType = FindPvsType();
            var pvs = pvsType == null ? null : GetPvsInstance(pair, pvsType);
            if (benchSerialize && pvs != null && pvsType != null)
            {
                var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                pvsType.GetField("ForceSerializeForBenchmarks", flags)?.SetValue(pvs, true);
            }

            if (Environment.GetEnvironmentVariable("BLOOD_DURATION") == "1")
            {
                const int size = 360;
                var actors = players.Select(x => x.AttachedEntity!.Value).ToArray();
                var centers = actors.Select(x => entMan.GetComponent<TransformComponent>(x).Coordinates).ToArray();
                var offsets = Enumerable.Range(0, 120)
                    .Select(t => new System.Numerics.Vector2(MathF.Cos(MathF.Tau * t / 120), MathF.Sin(MathF.Tau * t / 120)) * 1.5f).ToArray();
                var moves = 0;
                var skipped = 0;
                long beforeCpu = 0;
                long mainCpu = 0;
                RunnerProbe.After = () => mainCpu += DirectCompare.Cpu(3) - beforeCpu;
                RunnerProbe.Move = () =>
                {
                    if (moves is 0 or 1 or 10 or 100 or 359)
                        Console.WriteLine($"WholeWarmup moved={moves} ticks={RunnerProbe.Times.Count}");
                    beforeCpu = DirectCompare.Cpu(3);
                    for (var i = 0; i < actors.Length; i++)
                    {
                        if (!entMan.EntityExists(actors[i]) || players[i].AttachedEntity != actors[i])
                        {
                            skipped++;
                            continue;
                        }
                        transformSys.SetCoordinates(actors[i], centers[i].Offset(offsets[(moves + i * 17) % offsets.Length]));
                    }
                    moves++;
                };

                var native = new PhysicsQuickBench.NativeCompareCounters(entMan.System<SharedBroadphaseSystem>(), entMan.System<SharedPhysicsSystem>());
                void ReportTree(int step)
                {
                    var rows = new List<(string Kind, int Count, int Height, int Skew, int Nodes, EntityUid Uid)>();
                    void Row<T>(string kind, B2DynamicTree<T> t, EntityUid id)
                    {
                        if (t.ProxyCount < 4)
                            return;
                        rows.Add((kind, t.ProxyCount, t.Height, t.MaxBalance, t.NodeCount, id));
                    }
                    foreach (var (id, b) in entMan.AllComponentsList<BroadphaseComponent>())
                    {
                        Row("dynamic", b.DynamicTree.Tree, id);
                        Row("static", b.StaticTree.Tree, id);
                        Row("items", b.SundriesTree._b2Tree, id);
                        Row("fixed", b.StaticSundriesTree._b2Tree, id);
                    }
                    foreach (var row in rows.GroupBy(x => x.Kind))
                    {
                        var deepest = row.MaxBy(x => x.Height);
                        Console.WriteLine($"TreeOwner {step} {row.Key} {deepest.Uid}");
                        Console.WriteLine($"TreeDepth {step} {row.Key} {row.Count()} {row.Sum(x => x.Count)} {deepest.Count} {deepest.Height} {deepest.Skew} {deepest.Nodes}");
                    }
                    Console.WriteLine($"TreePhysics {step} {native.GetBpLong("NativeSingleQueries")} {native.GetBpLong("NativeContactQueries")} {native.GetSolverLong("NativeIslands")} {native.GetBpLong("Fallbacks")} {native.GetSolverLong("Fallbacks")} {pair.Server.Timing.CurTime.TotalSeconds:F1}");
                }
                ReportTree(-1);
                var atmos = entMan.System<Content.Server.Atmos.EntitySystems.AtmosphereSystem>();
                var power = entMan.System<Content.Server.Power.EntitySystems.PowerNetSystem>();
                var pathfinding = entMan.System<Content.Server.NPC.Pathfinding.PathfindingSystem>();
                long Counter(object obj, string name)
                {
                    if (obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic) == null)
                        throw new MissingFieldException(name);
                    return ReadBackendSignal(obj, name);
                }
                void ReportBackends(int block)
                {
                    var fallbacks = native.GetBpLong("Fallbacks") + native.GetSolverLong("Fallbacks") +
                                    Counter(atmos, "_nativeFallbacks") + Counter(power, "_nativeFallbacks") +
                                    Counter(pathfinding, "_nativeFallbacks");
                    Console.WriteLine($"WholeBackends {block} {native.GetBpLong("NativeSingleQueries")} {native.GetBpLong("NativeContactQueries")} {native.GetSolverLong("NativeIslands")} {Counter(atmos, "_nativeLindaRuns")} {Counter(atmos, "_nativeMonstermosRuns")} {Counter(atmos, "_nativeDeltaPressureRuns")} {Counter(power, "_nativeCutoverTicks")} {Counter(pathfinding, "_nativeAStarRuns")} {Counter(pathfinding, "_nativeBfsRuns")} {fallbacks} {pair.Server.Timing.CurTime.TotalSeconds:F1}");
                    Console.WriteLine($"WholeBranches {block} bp={native.GetBpLong("Fallbacks")} solver={native.GetSolverLong("Fallbacks")} atmos={Counter(atmos, "_nativeFallbacks")} power={Counter(power, "_nativeFallbacks")} path={Counter(pathfinding, "_nativeFallbacks")} expected={RunnerProbe.ExpectedPathMisses} "+string.Join(" ", RunnerProbe.Drops.OrderBy(kv=>kv.Key).Select(kv=>$"{kv.Key}={kv.Value}")));
                }
                Console.WriteLine($"WholeStart {Map} cpus={Environment.ProcessorCount} players={actors.Length} rate={cfg.GetCVar(CVars.NetTickrate)} centers={centers.Distinct().Count()}");
                Console.WriteLine($"WholeAssemblies {typeof(SharedPhysicsSystem).Assembly.ManifestModule.ModuleVersionId} {typeof(Content.Server.NPC.Pathfinding.PathfindingSystem).Assembly.ManifestModule.ModuleVersionId} {pvs?.GetType().Assembly.ManifestModule.ModuleVersionId}");
                Console.WriteLine($"ProbeReady {DateTime.UtcNow:HH:mm:ss}");
                var errors = pair.ServerLogHandler.FailingLogs;
                Console.WriteLine($"WholeBefore logs={errors.Count}");
                foreach (var entry in errors.Take(2))
                    Console.WriteLine(entry);
                var priorErrors = errors.Count;
                var mobSystem = entMan.System<Content.Shared.Mobs.Systems.MobStateSystem>();
                var hungerLevel = typeof(Content.Shared.Nutrition.Components.HungerComponent).GetField("CurrentThreshold")!;
                var thirstLevel = typeof(Content.Shared.Nutrition.Components.ThirstComponent).GetField("CurrentThirstThreshold")!;
                var actorSet = actors.ToHashSet();
                void ReportPopulation(int block)
                {
                    int alive=0,dead=0,actorAlive=0,actorDead=0,crit=0,npcCount=0,lowFood=0,lowDrink=0,rot=0,rotActors=0,rotMobs=0;
                    foreach (var (uid,c) in entMan.AllComponentsList<Content.Shared.Mobs.Components.MobStateComponent>())
                    {
                        var actor = actorSet.Contains(uid);
                        if (mobSystem.IsAlive(uid,c))
                        {
                            alive++;
                            if (actor) actorAlive++;
                        }
                        else if (mobSystem.IsDead(uid,c))
                        {
                            dead++;
                            if (actor) actorDead++;
                        }
                        else if (actor && mobSystem.IsCritical(uid,c)) crit++;
                    }
                    foreach (var (uid,_) in entMan.AllComponentsList<Content.Shared.NPC.ActiveNPCComponent>())
                    {
                        npcCount++;
                        if (entMan.TryGetComponent<Content.Shared.Nutrition.Components.HungerComponent>(uid,out var h) &&
                            Convert.ToByte(hungerLevel.GetValue(h)) is 1 or 2)
                            lowFood++;
                        if (entMan.TryGetComponent<Content.Shared.Nutrition.Components.ThirstComponent>(uid,out var t) &&
                            Convert.ToByte(thirstLevel.GetValue(t)) is 1 or 2)
                            lowDrink++;
                    }
                    foreach (var (uid,_) in entMan.AllComponentsList<Content.Shared.Atmos.Rotting.RottingComponent>())
                    {
                        rot++;
                        if (actorSet.Contains(uid)) rotActors++;
                        if (entMan.HasComponent<Content.Shared.Mobs.Components.MobStateComponent>(uid)) rotMobs++;
                    }
                    Console.WriteLine($"AgePopulation {block} {alive} {dead} {actorAlive} {actorDead} {crit} {npcCount} {lowFood} {lowDrink} {rot} {rotActors} {rotMobs}");
                }
                Console.WriteLine($"AgeVariant {(RunnerProbe.SkipRotGas ? 1 : 0)} {Stopwatch.Frequency}");
                ReportPopulation(-1);
                ReportBackends(-1);
                RunnerProbe.Active = true;
                try
                {
                    var rounds = int.Parse(Environment.GetEnvironmentVariable("WHOLE_BLOCKS") ?? "6");
                    var overall = Stopwatch.StartNew();
                    for (var block = 0; block < rounds && overall.Elapsed.TotalMinutes < 21; block++)
                    {
                        var prior = ReadBackendCounters(pvs);
                        var ac = GC.GetTotalAllocatedBytes(false);
                        var gs = GC.CollectionCount(2);
                        mainCpu = 0;
                        RunnerProbe.Times.Clear();
                        RunnerProbe.Stages.Clear();
                        Array.Clear(RunnerProbe.Marks);
                        RunnerProbe.VerifyGas = block % 9 == 0;
                        RunnerProbe.FastGas = "VABBABAAB"[block % 9] != 'A';
                        var clock = DirectCompare.Cpu(2);
                        var start = Stopwatch.GetTimestamp();
                        if (block == 0)
                        {
                            await pair.Server.WaitRunTicks(20).WaitAsync(TimeSpan.FromSeconds(60));
                            Console.WriteLine($"WholeEarly complete={RunnerProbe.Times.Count} logs={errors.Count-priorErrors}");
                            foreach (var error in errors.Skip(priorErrors).Take(3))
                                Console.WriteLine(error);
                            Console.Out.Flush();
                        }
                        await pair.Server.WaitRunTicks(block == 0 ? size - 20 : size).WaitAsync(TimeSpan.FromSeconds(135));
                        var cost = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                        var cpu = (DirectCompare.Cpu(2) - clock) / 1e6;
                        var alloc = GC.GetTotalAllocatedBytes(false) - ac;
                        var measured = RunnerProbe.Times.Order().Select(x => 1000.0 * x / Stopwatch.Frequency).ToArray();
                        var delta = Delta(prior, ReadBackendCounters(pvs));
                        var memory = GC.GetGCMemoryInfo();
                        Console.WriteLine($"DurationBlock {block} {measured.Length} {cost/size:F4} {cpu/size:F4} {measured.Average():F4} {measured[size/2]:F4} {measured[size*95/100]:F4} {measured[size*99/100]:F4} {measured[^1]:F4} {alloc/size} {memory.HeapSizeBytes/1048576} {memory.FragmentedBytes/1048576} {GC.CollectionCount(2)-gs} {entMan.EntityCount} {delta.CutoverTicks} {delta.WireAssembledSessions} {skipped}");
                        Console.WriteLine($"DurationParts {block} "+string.Join(" ", RunnerProbe.Stages.OrderByDescending(x => x.Value).Take(64).Select(x => $"{x.Key}={1e6*x.Value/Stopwatch.Frequency/size:F2}")));
                        Console.WriteLine($"WholeMain {block} {mainCpu / (1e6 * size):F5}");
                        ReportBackends(block);
                        ReportTree(block);
                        Console.WriteLine("AgeBlock "+block+" "+string.Join(" ",RunnerProbe.Marks));
                        ReportPopulation(block);
                        if (errors.Count != priorErrors)
                        {
                            Console.WriteLine($"WholeErrors {errors.Count-priorErrors}");
                            foreach (var message in errors.Skip(priorErrors).Take(3))
                                Console.WriteLine(message);
                            Console.Out.Flush();
                            throw new InvalidOperationException("Server logged errors during fixed population benchmark");
                        }
                        Console.Out.Flush();
                        ValidateBackend(nativeMode, ReadBackendSignal(pvs, "_nativeAvailable") != 0, delta, size, playerCount, true, true, "duration");
                        if (measured.Length != size || skipped != 0) throw new InvalidOperationException("Changed population");
                    }
                    if (moves != size * rounds) throw new InvalidOperationException("Run did not finish");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"WholeStopped moves={moves}, completed={RunnerProbe.Times.Count}: {ex}");
                    Console.Out.Flush();
                    if (ex is TimeoutException)
                        Environment.Exit(91);
                    throw;
                }
                finally
                {
                    RunnerProbe.Active = false;
                    RunnerProbe.Move = null;
                    RunnerProbe.After = null;
                }
                return;
            }

            // Warm up static ticks.
            for (var i = 0; i < 5; i++)
                pair.Server.PvsTick(players);

            var staticResult = Measure(pair, players, dirtyTargets, entMan, dirty: false, staticIterations, pvs);

            // Pirate: a fixed 1% sample sits between a stationary scene and a full map burst.
            if (Environment.GetEnvironmentVariable("PVS_BENCH_MIXED") == "1")
            {
                var subset = dirtyTargets.Where((_, index) => index % 100 == 0).ToArray();
                for (var i = 0; i < 5; i++)
                {
                    Dirty(pair, entMan, subset);
                    pair.Server.PvsTick(players);
                }

                var mixed = Measure(pair, players, subset, entMan, dirty: true, dirtyIterations, pvs);
                ValidateBackend(nativeMode, ReadBackendSignal(pvs, "_nativeAvailable") != 0, mixed.Backend,
                    dirtyIterations, playerCount, benchSerialize, nativeWire, "mixed");
                PrintBackend("mixed", mixed.Backend, dirtyIterations, nativeMode, benchSerialize, nativeWire);
                Console.WriteLine($"Mixed targets: {subset.Length}, logical processors: {Environment.ProcessorCount}");
                PrintResult("MixedTick ", mixed);
            }

            // Warm up dirty ticks.
            for (var i = 0; i < 3; i++)
            {
                Dirty(pair, entMan, dirtyTargets);
                pair.Server.PvsTick(players);
            }

            var dirtyResult = Measure(pair, players, dirtyTargets, entMan, dirty: true, dirtyIterations, pvs);

            if (Environment.GetEnvironmentVariable("PVS_OVERLAP") != null)
                PrintOverlapStats(pair, players);

            if (Environment.GetEnvironmentVariable("PVS_QUICK_DEBUG") != null)
            {
                var sampleUid = dirtyTargets[0].Uid;
                var sampleComp = dirtyTargets[0].Comp;
                var sampleMeta = entMan.GetComponent<MetaDataComponent>(sampleUid);
                var playerUid = players[0].AttachedEntity!.Value;
                var playerComp = entMan.GetComponent<TransformComponent>(playerUid);
                var playerMeta = entMan.GetComponent<MetaDataComponent>(playerUid);
                Console.WriteLine($"DEBUG curTick={pair.Server.Timing.CurTick} sampleLast={sampleComp.LastModifiedTick} sampleMetaLast={sampleMeta.EntityLastModifiedTick} playerLast={playerComp.LastModifiedTick} playerMetaLast={playerMeta.EntityLastModifiedTick}");
                await pair.Server.WaitPost(() =>
                {
                    entMan.Dirty(sampleUid, sampleComp);
                    entMan.Dirty(playerUid, playerComp);
                });
                Console.WriteLine($"DEBUG after dirty curTick={pair.Server.Timing.CurTick} sampleLast={sampleComp.LastModifiedTick} sampleMetaLast={sampleMeta.EntityLastModifiedTick} playerLast={playerComp.LastModifiedTick} playerMetaLast={playerMeta.EntityLastModifiedTick}");
                var alloc0 = GC.GetTotalAllocatedBytes(true);
                pair.Server.PvsTick(players);
                Console.WriteLine($"DEBUG one tick alloc={(GC.GetTotalAllocatedBytes(true) - alloc0) / 1024.0:F1} KB");
            }

            var nativeLoaded = ReadBackendSignal(pvs, "_nativeAvailable") != 0;
            ValidateBackend(nativeMode, nativeLoaded, staticResult.Backend, staticIterations, playerCount, benchSerialize, nativeWire, "static");
            ValidateBackend(nativeMode, nativeLoaded, dirtyResult.Backend, dirtyIterations, playerCount, benchSerialize, nativeWire, "dirty");

            Console.WriteLine($"=== PVS quick bench: {playerCount} players, dirty targets: {dirtyTargets.Length} ===");
            Console.WriteLine($"Backend: requested={nativeMode}, nativeLoaded={nativeLoaded}, csharpShared={csharpShared}, benchSerialize={benchSerialize}, nativeWire={nativeWire}");
            PrintBackend("static", staticResult.Backend, staticIterations, nativeMode, benchSerialize, nativeWire);
            PrintBackend("dirty", dirtyResult.Backend, dirtyIterations, nativeMode, benchSerialize, nativeWire);
            PrintResult("StaticTick", staticResult);
            PrintResult("DirtyTick ", dirtyResult);
        }
        finally
        {
            Console.WriteLine($"WholeReturning errors={pair.ServerLogHandler.FailingLogs.Count}");
            Console.Out.Flush();
            await pair.Server.RemoveAllDummySessions().WaitAsync(TimeSpan.FromSeconds(30));
            Console.WriteLine("WholeDisconnected");
            // No recycling between processes. Check the simulation errors directly above.
            await pair.KillAsync().WaitAsync(TimeSpan.FromSeconds(30));
            Console.WriteLine("WholeReturned");
            PoolManager.Shutdown();
        }
    }


    private static void PrintOverlapStats(TestPair pair, ICommonSession[] players)
    {
        var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var pvsType = AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetType("Robust.Server.GameStates.PvsSystem"))
            .FirstOrDefault(t => t != null);
        if (pvsType == null)
            return;

        var sysMan = pair.Server.ResolveDependency<IEntitySystemManager>();
        var pvs = sysMan.GetEntitySystem(pvsType);
        var playerData = (IDictionary?)pvsType.GetField("PlayerData", flags)!.GetValue(pvs);
        if (playerData == null)
            return;

        object? Field(object obj, string name) => obj.GetType().GetField(name, flags)?.GetValue(obj);
        static uint TickValue(object tick) => (uint)tick.GetType().GetField("Value")!.GetValue(tick)!;

        var sentTick = pair.Server.Timing.CurTick.Value - 1;
        var sentTickObj = new Robust.Shared.Timing.GameTick(sentTick);
        var total = 0;
        var sessionsWithData = 0;
        var uniqueIds = new HashSet<int>();
        var uniqueFromTick = new HashSet<(int, uint)>();
        var uniqueAcked = new HashSet<(int, uint)>();

        foreach (var player in players)
        {
            if (!playerData.Contains(player))
                continue;
            var session = playerData[player]!;
            var prev = Field(session, "PreviouslySent")!;
            var tryGet = prev.GetType().GetMethods(flags).First(m => m.Name == "TryGetValue" && m.GetParameters().Length == 2);
            var args = new object?[] { sentTickObj, null };
            if (!(bool)tryGet.Invoke(prev, args)! || args[1] == null)
                continue;

            sessionsWithData++;
            var fromTick = TickValue(Field(session, "FromTick")!);
            var sessionCount = 0;
            var sessionHash = 14695981039346656037UL;
            var dataMemory = Field(session, "DataMemory")!;
            var getRef = dataMemory.GetType().GetMethods(flags).First(m =>
                m.Name == "GetRef" && !m.IsGenericMethod && m.GetParameters().Length == 1 &&
                m.GetParameters()[0].ParameterType == typeof(int));

            foreach (var ptr in (IEnumerable)args[1]!)
            {
                var idx = (int)ptr.GetType().GetProperty("Index", flags)!.GetValue(ptr)!;
                total++;
                sessionCount++;
                sessionHash ^= (uint)idx;
                sessionHash *= 1099511628211UL;
                uniqueIds.Add(idx);
                uniqueFromTick.Add((idx, fromTick));
                var data = getRef.Invoke(dataMemory, new object[] { idx })!;
                var acked = TickValue(Field(data, "EntityLastAcked")!);
                uniqueAcked.Add((idx, acked));
            }

            if (Environment.GetEnvironmentVariable("PVS_SESSION_HASH") != null)
            {
                Console.WriteLine(
                    $"SessionHash[{sessionsWithData - 1}] count={sessionCount} hash={sessionHash:X16}");
            }
        }

        var fromTickReuse = uniqueFromTick.Count == 0 ? 0 : (double)total / uniqueFromTick.Count;
        var ackedReuse = uniqueAcked.Count == 0 ? 0 : (double)total / uniqueAcked.Count;
        Console.WriteLine(
            $"Overlap: sessions={sessionsWithData}, toSendTotal={total}, uniqueEntities={uniqueIds.Count}, " +
            $"unique(entity,fromTick)={uniqueFromTick.Count} (reuse x{fromTickReuse:F2}), " +
            $"unique(entity,lastAcked)={uniqueAcked.Count} (x{ackedReuse:F2})");
    }

    private static void Dirty(TestPair pair, IEntityManager entMan, (EntityUid Uid, TransformComponent Comp)[] targets)
    {
        pair.Server.WaitPost(() =>
        {
            foreach (var (uid, comp) in targets)
                entMan.Dirty(uid, comp);
        }).Wait();
    }

    private readonly record struct BackendCounters(
        int CutoverTicks,
        int CutoverFallbacks,
        long ShadowChecks,
        long ShadowMismatches,
        long DirectShadowChecks,
        long DirectShadowMismatches,
        long WireChecks,
        long WireMismatches,
        int WireAssembledSessions,
        int WireFallbacks);

    private static BackendCounters ReadBackendCounters(object? pvs)
    {
        if (pvs == null)
            return default;
        return new BackendCounters(
            (int)(ReadBackendSignal(pvs, "_nativeCutoverTicks")),
            (int)(ReadBackendSignal(pvs, "_nativeCutoverFallbacks")),
            ReadBackendSignal(pvs, "_nativeShadowChecks"),
            ReadBackendSignal(pvs, "_nativeShadowMismatches"),
            ReadBackendSignal(pvs, "_nativeDirectShadowChecks"),
            ReadBackendSignal(pvs, "_nativeDirectShadowMismatches"),
            ReadBackendSignal(pvs, "_nativeWireShadowChecks"),
            ReadBackendSignal(pvs, "_nativeWireShadowMismatches"),
            (int)(ReadBackendSignal(pvs, "_nativeWireAssembledSessions")),
            (int)(ReadBackendSignal(pvs, "_nativeWireFallbacks")));
    }

    private static long ReadBackendSignal(object? pvs, string name)
    {
        if (pvs == null)
            return 0;
        var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var field = pvs.GetType().GetField(name, flags);
        if (field?.GetValue(pvs) is IConvertible value)
            return value.ToInt64(System.Globalization.CultureInfo.InvariantCulture);
        return 0;
    }

    private static BackendCounters Delta(BackendCounters before, BackendCounters after) =>
        new(
            after.CutoverTicks - before.CutoverTicks,
            after.CutoverFallbacks - before.CutoverFallbacks,
            after.ShadowChecks - before.ShadowChecks,
            after.ShadowMismatches - before.ShadowMismatches,
            after.DirectShadowChecks - before.DirectShadowChecks,
            after.DirectShadowMismatches - before.DirectShadowMismatches,
            after.WireChecks - before.WireChecks,
            after.WireMismatches - before.WireMismatches,
            after.WireAssembledSessions - before.WireAssembledSessions,
            after.WireFallbacks - before.WireFallbacks);

    private static void ValidateBackend(
        int requestedMode,
        bool nativeLoaded,
        BackendCounters counters,
        int iterations,
        int playerCount,
        bool benchSerialize,
        bool nativeWire,
        string label)
    {
        if (requestedMode == 2 && counters.CutoverTicks != iterations)
        {
            throw new InvalidOperationException(
                $"Requested PVS_NATIVE=2 ({label}): only {counters.CutoverTicks}/{iterations} ticks used native cutover " +
                $"(nativeLoaded={nativeLoaded}, engineFallbacks={counters.CutoverFallbacks}, " +
                $"cutoverTicks={counters.CutoverTicks}); refusing to report a C# baseline measurement as native.");
        }

        if (requestedMode == 2 && benchSerialize && nativeWire)
        {
            var expectedSessions = iterations * playerCount;
            if (counters.WireAssembledSessions != expectedSessions || counters.WireFallbacks != 0)
            {
                throw new InvalidOperationException(
                    $"Requested PVS_NATIVE=2 + PVS_BENCH_SERIALIZE=1 + PVS_NATIVE_WIRE=1 ({label}): " +
                    $"wireAssembled={counters.WireAssembledSessions}/{expectedSessions}, wireFallbacks={counters.WireFallbacks}.");
            }
        }

        if (requestedMode == 1)
        {
            if (counters.ShadowChecks == 0 || counters.DirectShadowChecks == 0 || counters.WireChecks == 0)
            {
                throw new InvalidOperationException(
                    $"Requested PVS_NATIVE=1 ({label}): no native shadow checks ran " +
                    $"(nativeLoaded={nativeLoaded}, shadowChecks={counters.ShadowChecks}, " +
                    $"directChecks={counters.DirectShadowChecks}, wireChecks={counters.WireChecks}).");
            }

            if (counters.ShadowMismatches != 0
                || counters.DirectShadowMismatches != 0
                || counters.WireMismatches != 0)
            {
                throw new InvalidOperationException(
                    $"Requested PVS_NATIVE=1 ({label}): shadow mismatches={counters.ShadowMismatches}, " +
                    $"directShadowMismatches={counters.DirectShadowMismatches}, " +
                    $"wireMismatches={counters.WireMismatches}.");
            }
        }
    }

    private static void PrintBackend(
        string label,
        BackendCounters counters,
        int iterations,
        int requestedMode,
        bool benchSerialize,
        bool nativeWire)
    {
        if (requestedMode == 2)
        {
            var wirePart = benchSerialize
                ? $", wireAssembled={counters.WireAssembledSessions}, wireFallbacks={counters.WireFallbacks}, nativeWire={nativeWire}"
                : "";
            Console.WriteLine(
                $"  {label}: nativeCutoverTicks={counters.CutoverTicks}/{iterations}, " +
                $"fallbackTicks={iterations - counters.CutoverTicks}, engineFallbacks={counters.CutoverFallbacks}{wirePart}");
        }
        else if (requestedMode == 1)
        {
            Console.WriteLine(
                $"  {label}: shadowChecks={counters.ShadowChecks}, shadowMismatches={counters.ShadowMismatches}, " +
                $"directChecks={counters.DirectShadowChecks}, directMismatches={counters.DirectShadowMismatches}, " +
                $"wireChecks={counters.WireChecks}, wireMismatches={counters.WireMismatches}");
        }
        else
        {
            Console.WriteLine($"  {label}: backend=csharp");
        }
    }

    private static Type? FindPvsType() =>
        AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetType("Robust.Server.GameStates.PvsSystem"))
            .FirstOrDefault(t => t != null);

    private static object? GetPvsInstance(TestPair pair, Type pvsType)
    {
        var sysMan = pair.Server.ResolveDependency<IEntitySystemManager>();
        return sysMan.GetEntitySystem(pvsType);
    }

    private readonly record struct Measurement(double MsPerTick, double CpuMsPerTick, double BytesPerTick,
        double Gen0PerTick, BackendCounters Backend, double P50, double P95);

    private static void PrintResult(string label, Measurement result)
    {
        Console.WriteLine($"{label}: {result.MsPerTick:F3} ms/tick, cpu {result.CpuMsPerTick:F3} cpu-ms/tick, " +
                          $"alloc {result.BytesPerTick / 1024.0 / 1024.0:F2} MiB/tick ({result.BytesPerTick:F0} B/tick), " +
                          $"gen0 {result.Gen0PerTick:F2}, p50 {result.P50:F3} ms, p95 {result.P95:F3} ms");
    }

    private static Measurement Measure(
        TestPair pair,
        ICommonSession[] players,
        (EntityUid Uid, TransformComponent Comp)[] targets,
        IEntityManager entMan,
        bool dirty,
        int iterations,
        object? pvs)
    {
        var sw = new Stopwatch();
        long allocTotal = 0;
        var gen0Total = 0;
        var cpuTotal = TimeSpan.Zero;
        var backendBefore = ReadBackendCounters(pvs);
        using var process = Process.GetCurrentProcess();
        var samples = new double[iterations];

        for (var i = 0; i < iterations; i++)
        {
            if (dirty)
                Dirty(pair, entMan, targets);

            var allocStart = GC.GetTotalAllocatedBytes(true);
            var gen0Start = GC.CollectionCount(0);
            var cpuStart = process.TotalProcessorTime;
            var previous = sw.ElapsedTicks;
            sw.Start();
            pair.Server.PvsTick(players);
            sw.Stop();
            samples[i] = (sw.ElapsedTicks - previous) * 1000d / Stopwatch.Frequency;
            cpuTotal += process.TotalProcessorTime - cpuStart;
            allocTotal += GC.GetTotalAllocatedBytes(true) - allocStart;
            gen0Total += GC.CollectionCount(0) - gen0Start;
        }

        var backendAfter = ReadBackendCounters(pvs);
        Array.Sort(samples);
        return new Measurement(sw.Elapsed.TotalMilliseconds / iterations,
            cpuTotal.TotalMilliseconds / iterations,
            allocTotal / (double)iterations,
            gen0Total / (double)iterations,
            Delta(backendBefore, backendAfter),
            samples[(iterations - 1) / 2],
            samples[(int)Math.Ceiling(iterations * 0.95) - 1]);
    }
}
