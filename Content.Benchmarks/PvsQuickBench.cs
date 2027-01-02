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

    private const string Map = "Maps/_Goobstation/box.yml";
    private const int ShuffleTicks = 10;
    private const int StaticIterations = 30;
    private const int DirtyIterations = 20;

    private static async Task CheckFullReset(int mode)
    {
        var pair = await PoolManager.GetServerClient(
            new PoolSettings { Connected = true, Dirty = true },
            testContext: new ExternalTestContext("PvsBudgetReset", StreamWriter.Null));
        try
        {
            var (server, client) = pair;
            server.CfgMan.SetCVar(CVars.NetPVS,true);
            server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNative,mode);
            server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNativeWire,true);
            server.CfgMan.SetCVar(CVars.NetPvsAsync,false);
            await pair.CreateTestMap();
            var entMan=server.EntMan;
            var overrides=server.System<PvsOverrideSystem>();
            var probes=new EntityUid[3];
            await server.WaitPost(() =>
            {
                EntityUid Make()
                {
                    var uid=entMan.SpawnEntity("MobHuman", MapCoordinates.Nullspace);
                    overrides.AddSessionOverride(uid,pair.Player!);
                    return uid;
                }
                probes[0]=Make();
                for(var j=0;j<105;j++)
                {
                    var other = entMan.SpawnEntity(null,MapCoordinates.Nullspace);
                    overrides.AddSessionOverride(other,pair.Player!);
                }
                probes[1]=Make();
                probes[2]=Make();
                overrides.AddForceSend(probes[2],pair.Player!);
            });
            await pair.RunTicksSync(32);
            var ids=probes.Select(uid=>entMan.GetNetEntity(uid)).ToArray();
            var before=ids.Select(net=>client.EntMan.GetComponent<MetaDataComponent>(client.EntMan.GetEntity(net))).ToArray();
            await server.ExecuteCommand("dirty");
            await pair.RunTicksSync(10);
            await client.ExecuteCommand("resetallents");
            await pair.RunTicksSync(5);
            var previous=before.Select(m=>m.LastStateApplied).ToArray();
            await client.ExecuteCommand("fullstatereset");
            for(int t=1;t<=20;t++)
            {
                await pair.RunTicksSync(1);
                foreach(var i in new[]{0,1,2})
                {
                    var live=client.EntMan.TryGetEntity(ids[i], out var current) && client.EntMan.HasComponent<MetaDataComponent>(current.Value)
                        ? client.EntMan.GetComponent<MetaDataComponent>(current.Value) : null;
                    if (t is 1 or 3 or 5 or 10 or 20)
                        Console.WriteLine($"RESET native={mode} slot={i} age={t} before={previous[i]} refTick={before[i].LastStateApplied} originalDeleted={before[i].Deleted} currentTick={live?.LastStateApplied} same={ReferenceEquals(live,before[i])} server={server.Timing.CurTick}");
                    if (t==20 && (live==null || live.LastStateApplied<=previous[i]))
                        throw new InvalidOperationException($"Live PVS probe {i} did not receive a new state");
                }
            }
            var pvs=GetPvsInstance(pair,FindPvsType()!);
            Console.WriteLine($"RESET requested={mode} native={ReadBackendSignal(pvs,"_nativeCutoverTicks")} fallbacks={ReadBackendSignal(pvs,"_nativeCutoverFallbacks")}");
        }
        finally { await pair.DisposeAsync(); }
    }

    public static async Task RunAsync(int playerCount)
    {
#if !DEBUG
        // Launched via `dotnet run --project Content.Benchmarks`, cwd is bin/Content.Benchmarks.
        ProgramShared.PathOffset = "";
#endif
        PoolManager.Startup();
        await CheckFullReset(Environment.ProcessorCount == 4 ? 2 : 0);

        var logOut = Environment.GetEnvironmentVariable("PVS_NATIVE_DEBUG") != null ? Console.Out : StreamWriter.Null;
        var pair = await PoolManager.GetServerClient(testContext: new ExternalTestContext("PvsQuick", logOut));
        try
        {
            var entMan = pair.Server.ResolveDependency<IEntityManager>();
            pair.Server.CfgMan.SetCVar(CVars.NetPVS, true);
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

            var spawns = entMan.AllComponentsList<WarpPointComponent>()
                .OrderBy(x => x.Component.Location)
                .Select(x => entMan.GetComponent<TransformComponent>(x.Uid).Coordinates)
                .ToArray();

            var players = await pair.Server.AddDummySessions(playerCount);
            // Dummy sessions are created with status Connected; PVS skips sessions that are not InGame.
            // No engine edits wanted, so set it through the internal interface via reflection.
            var sessionInternal = typeof(ICommonSession).Assembly.GetType("Robust.Shared.Player.ICommonSessionInternal")!;
            var setStatus = sessionInternal.GetMethod("SetStatus")!;
            foreach (var player in players)
                setStatus.Invoke(player, new object[] { SessionStatus.InGame });

            await pair.Server.WaitPost(() =>
            {
                var mind = pair.Server.System<MindSystem>();
                for (var i = 0; i < playerCount; i++)
                {
                    var pos = spawns[i % spawns.Length];
                    var uid = entMan.SpawnEntity("MobHuman", pos);
                    pair.Server.ConsoleHost.ExecuteCommand($"setoutfit {entMan.GetNetEntity(uid)} CaptainGear");
                    mind.ControlMob(players[i].UserId, uid);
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

            if (pvs != null && pvsType != null && Environment.GetEnvironmentVariable("PVS_SCALING") == "1")
            {
                var movers = players.Select(x => x.AttachedEntity!.Value).ToArray();
                var startPos = movers.Select(x => entMan.GetComponent<TransformComponent>(x).Coordinates).ToArray();
                var perTick = dirtyTargets.Where((_,i) => i % 100 == 0).ToArray();
                var limit = pvsType.GetField("BenchLimit")!;
                var stages = (long[])pvsType.GetField("BenchSteps")!.GetValue(null)!;
                void MovePlayers(int step) => pair.Server.WaitPost(() =>
                {
                    for (int m=0; m < movers.Length; ++m)
                    {
                        float t = MathF.Tau * (step % 180) / 180f + m * 1.33f;
                        float r = (m % 4) switch { 0 => 4f, 1 => 2f, 2 => 3f, _ => 0f };
                        if (r==0f) continue;
                        var pos=startPos[m].Offset(new System.Numerics.Vector2(r * MathF.Cos(t), r * MathF.Sin(t)));
                        transformSys.SetCoordinates(movers[m],pos);
                    }
                }).Wait();
                Console.WriteLine($"SCALING sessions={playerCount} cpus={Environment.ProcessorCount} moves={movers.Length} dirty={perTick.Length}");
                var caps = Environment.ProcessorCount>=6 ? new[]{6,4,2,3,3,2,4,6} : new[]{4,3,2,2,3,4};
                for(int step=0;step<720;step++)
                {
                    MovePlayers(step);
                    Dirty(pair,entMan,perTick);
                    pair.Server.PvsTick(players);
                }
                foreach(var mode in new[]{"Moving","Mixed","Static","Moving"})
                {
                    foreach (var cap in caps)
                    {
                        var n=mode=="Moving"?360:160;
                        limit.SetValue(null,cap);
                        Action<int>? action=mode=="Moving"?MovePlayers:null;
                        for(int warmup=0;warmup<180;warmup++)
                        {
                            action?.Invoke(warmup);
                            if(mode!="Static")Dirty(pair,entMan,perTick);
                            pair.Server.PvsTick(players);
                        }
                        Array.Clear(stages);
                        var result=Measure(pair,players,perTick,entMan,mode!="Static",n,pvs,action);
                        ValidateBackend(nativeMode, ReadBackendSignal(pvs, "_nativeAvailable") != 0, result.Backend, n, playerCount, benchSerialize, nativeWire, mode);
                        Console.WriteLine($"PIRATE_PVS_CAP={cap}");
                        PrintBackend(mode,result.Backend,n,nativeMode,benchSerialize,nativeWire);
                        PrintResult(mode+"Tick",result);
                        Console.WriteLine($"STAGES {mode} {cap} "+string.Join(" ",stages.Take(7).Select(x=>(x * 1e6 / n / Stopwatch.Frequency).ToString("F2")))+$" tasks={stages[7]/n} visible={stages[8]/n} degree={stages[9]/n}");
                    }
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
            try
            {
                await pair.DisposeAsync();
            }
            catch
            {
                // Quick benchmark process is about to exit; ignore NUnit log assertions from test pair recycling.
            }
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
        double Gen0PerTick, BackendCounters Backend, double P50, double P95, double P99);

    private static void PrintResult(string label, Measurement result)
    {
        Console.WriteLine($"{label}: {result.MsPerTick:F3} ms/tick, cpu {result.CpuMsPerTick:F3} cpu-ms/tick, " +
                          $"alloc {result.BytesPerTick / 1024.0 / 1024.0:F2} MiB/tick ({result.BytesPerTick:F0} B/tick), " +
                          $"gen0 {result.Gen0PerTick:F2}, p50 {result.P50:F3} ms, p95 {result.P95:F3} ms, p99 {result.P99:F3} ms");
    }

    private static Measurement Measure(
        TestPair pair,
        ICommonSession[] players,
        (EntityUid Uid, TransformComponent Comp)[] targets,
        IEntityManager entMan,
        bool dirty,
        int iterations,
        object? pvs, Action<int>? move = null)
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
            move?.Invoke(i);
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
            samples[(int)Math.Ceiling(iterations * 0.95) - 1], samples[(int)Math.Ceiling(iterations * 0.99) - 1]);
    }
}
