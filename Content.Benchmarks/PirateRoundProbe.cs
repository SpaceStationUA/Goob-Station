// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime;
using System.Threading.Tasks;
using Content.IntegrationTests;
using Content.Server.Atmos;
using Content.Server.Mind;
using Content.Server.NPC.Pathfinding;
using Content.Server.Power;
using Content.Shared.Warps;
using Robust.Server.GameStates;
using Robust.Server.Physics;
using Robust.Shared;
using Robust.Shared.ContentPack;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Replays;
using Robust.Shared.Utility;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Content.Benchmarks;

public static class PirateRoundProbe
{
    public static async Task RunAsync(string map, string build, bool record)
    {
        const int clients = 40;
        const int count = 450;
        const int warm = 8;
        ProgramShared.PathOffset = "";
        PoolManager.Startup();
        try
        {
            await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true },
                testContext: new ExternalTestContext("RoundAB", StreamWriter.Null));
            Console.WriteLine($"ROUND-ASM build={build} server={typeof(MindSystem).Module.ModuleVersionId} shared={typeof(WarpPointComponent).Module.ModuleVersionId}");
            var server = pair.Server;
            var em = server.ResolveDependency<IEntityManager>();
            var cfg = server.CfgMan;
            cfg.SetCVar(CVars.NetTickrate, 45);
            cfg.SetCVar(CVars.NetPVS, true);
            // The integration pool forces one worker unless this CVar is restored explicitly.
            cfg.SetCVar(CVars.ThreadParallelCount, 0);
            var parallel = server.ResolveDependency<Robust.Shared.Threading.IParallelManager>();
            var limit = Math.Min(Environment.ProcessorCount, parallel.ParallelProcessCount);
            Console.WriteLine($"PARALLEL cvar={cfg.GetCVar(CVars.ThreadParallelCount)} available={parallel.ParallelProcessCount} limit={limit}");
            if (limit < 2 || limit != Environment.ProcessorCount)
                throw new InvalidOperationException("Native parallel planning is disabled or limited");
            cfg.SetCVar(CVars.NetPvsAsync, true);
            cfg.SetCVar(CVars.NetPvsCompressLevel, -1);
            cfg.SetCVar(CVars.ReplayMaxCompressedSize, 2097152L);
            cfg.SetCVar(CVars.ReplayMaxUncompressedSize, 4194304L);
            cfg.SetCVar(PvsNativeCVars.NetPvsNative, 2);
            cfg.SetCVar(PvsNativeCVars.NetPvsNativeWire, true);
            cfg.SetCVar(PhysicsNativeCVars.BroadphaseNative, 2);
            cfg.SetCVar(PhysicsNativeCVars.SolverNative, 2);
            cfg.SetCVar(PowerNativeCVars.PowerNative, 2);
            cfg.SetCVar(PathfindingNativeCVars.PathNative, 2);
            cfg.SetCVar(AtmosNativeCVars.AtmosNative, 2);
            cfg.SetCVar(CVars.ReplayServerRecordingEnabled, record);
            server.ResolveDependency<IRobustRandom>().SetSeed(42);
            var replay = server.ResolveDependency<IReplayRecordingManager>();
            var resources = server.ResolveDependency<IResourceManager>();
            var transform = em.System<SharedTransformSystem>();
            var pvsType = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a=>a.GetType("Robust.Server.GameStates.PvsSystem")).First(t=>t!=null)!;
            var pvs = server.ResolveDependency<IEntitySystemManager>().GetEntitySystem(pvsType);
            var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            pvsType.GetField("ForceSerializeForBenchmarks", flags)!.SetValue(pvs, true);
            long Get(string field) => Convert.ToInt64(pvsType.GetField(field, flags)!.GetValue(pvs));
            Console.WriteLine($"ROUND-SETUP map={map} build={build} replay={record} cpu={Environment.ProcessorCount} gc={GCSettings.IsServerGC} ticks={server.Timing.TickRate}");
            await server.WaitPost(() =>
            {
                var opts = DeserializationOptions.Default with { InitializeMaps = true };
                if (!em.System<MapLoaderSystem>().TryLoadMap(new ResPath($"Maps/_Goobstation/{map}.yml"), out _, out _, opts))
                    throw new InvalidOperationException("Map load failed");
            });

            var pos = em.AllComponentsList<WarpPointComponent>().OrderBy(x => x.Component.Location)
                .Select(x => em.GetComponent<TransformComponent>(x.Uid).Coordinates).ToArray();
            var players = await server.AddDummySessions(clients);
            // Normal login initializes per-session state such as the gas overlay chunk cache.
            await server.WaitPost(() =>
            {
                foreach (var player in players)
                    if (player.Status == SessionStatus.Connected)
                        server.PlayerMan.JoinGame(player);
            });
            var mobs = new EntityUid[clients];
            await server.WaitPost(() =>
            {
                var minds = server.System<MindSystem>();
                for (var i = 0; i < clients; ++i)
                {
                    var uid = mobs[i] = em.SpawnEntity("MobHuman", pos[i % pos.Length]);
                    server.ConsoleHost.ExecuteCommand($"setoutfit {em.GetNetEntity(uid)} CaptainGear");
                    minds.ControlMob(players[i].UserId, uid);
                }
                if (record && !replay.TryStartRecording(resources.UserData, "roundprobe", overwrite: true))
                    throw new InvalidOperationException("Replay failed to start");
            });
            var step = 0;
            void Move()
            {
                for (var i = 0; i < 30; ++i)
                {
                    var a = i * 0.71f + step * 0.06f;
                    var v = new Vector2(MathF.Cos(a), MathF.Sin(a)) * 1.15f;
                    transform.SetCoordinates(mobs[i], pos[i % pos.Length].Offset(v));
                }
                ++step;
            }
            Action move = Move;
            async Task Tick()
            {
                await server.WaitPost(move);
                await server.WaitRunTicks(1);
            }
            void Drain() => pvsType.GetMethod("WaitSendTask", flags)!.Invoke(pvs, null);
            var pm = pvsType;
            var toggle = pm.GetField("BenchVariant")!;
            long Read(string field) => (long)pm.GetField(field)!.GetValue(null)!;
            using var process = Process.GetCurrentProcess();
            var order = new[] { "ABBA", "BAAB" };
            var origin = server.Timing.CurTime;
            var narrow = Environment.GetEnvironmentVariable("BENCH_NARROW")!;
            var wide = Environment.GetEnvironmentVariable("BENCH_WIDE")!;
            if (string.IsNullOrEmpty(wide) || string.IsNullOrEmpty(narrow) || wide == narrow)
                throw new InvalidOperationException("CPU lists required");
            for (var n = -warm; n < 540; n++)
            {
                var group = n < 0 ? (n + warm) / 4 : n / 4;
                var row = group / 4;
                var fewer = (group % 4 == (map == "box" ? 1 : 2));
                var variant = order[(row + group + (map == "delta" ? 1 : 0)) % 2][(n + warm) % 4] - 'A';
                if (n % 4 == 0)
                {
                    var cpus = fewer ? narrow : wide;
                    using var affinity = Process.Start(new ProcessStartInfo
                    {
                        FileName = "taskset",
                        ArgumentList = { "-a", "-p", "-c", cpus, Environment.ProcessId.ToString() },
                        UseShellExecute = false,
                        RedirectStandardOutput = true
                    })!;
                    var details = await affinity.StandardOutput.ReadToEndAsync();
                    await affinity.WaitForExitAsync();
                    if (affinity.ExitCode != 0 || details.Length == 0)
                        throw new InvalidOperationException("Failed to constrain this diagnostic process");
                    Console.WriteLine($"AFFINITY n={n} fewer={fewer} cpus={cpus} reported={Environment.ProcessorCount} lines={details.Count(c => c == '\n')}");
                }
                await server.WaitPost(() => toggle.SetValue(null, variant));
                var startBuild = Read("BenchBuildTime");
                var startTasks = Read("BenchTasks");
                var startBuilt = Read("BenchWireBuilt");
                var startLimit = Read("BenchLimit");
                var startNative = Read("BenchNative");
                var startParse = Read("BenchParse");
                var startCalls = Read("BenchCalls");
                var startElapsed = Read("BenchPlan");
                var startBatches = Read("BenchVisible");
                var payloadCount = Get("_benchPayloads");
                if (n == 0)
                {
                    Console.WriteLine($"CONFIG async={cfg.GetCVar(CVars.NetPvsAsync)} level={cfg.GetCVar(CVars.NetPvsCompressLevel)} payloads={payloadCount}");
                    Console.WriteLine($"ROUND-WARM entities={em.Count<MetaDataComponent>()} sessions={players.Count(p=>p.Status==SessionStatus.InGame)} replay={replay.IsRecording}");
                }
                var ticks = Get("_nativeCutoverTicks");
                var fb = Get("_nativeCutoverFallbacks");
                var assembled = Get("_nativeWireAssembledSessions");
                var missed = Get("_nativeWireFallbacks");
                var startTick = server.Timing.CurTick.Value;
                var replayBefore = record ? replay.GetReplayStats() : default;
                var times = new double[count];
                var gc = GC.GetTotalPauseDuration();
                var gen0 = GC.CollectionCount(0);
                var gen2 = GC.CollectionCount(2);
                var allocated = GC.GetTotalAllocatedBytes(true);
                var cpu = process.TotalProcessorTime;
                for (var i = 0; i < count; ++i)
                {
                    var t0 = Stopwatch.GetTimestamp();
                    await Tick();
                    times[i] = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                }
                await server.WaitPost(Drain);
                var cpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds;
                var alloc = GC.GetTotalAllocatedBytes(true) - allocated;
                var gcMs = (GC.GetTotalPauseDuration() - gc).TotalMilliseconds;
                var advanced = server.Timing.CurTick.Value - startTick;
                var successes = Get("_nativeCutoverTicks") - ticks;
                var fallback = Get("_nativeCutoverFallbacks") - fb;
                var wire = Get("_nativeWireAssembledSessions") - assembled;
                var wireFallback = Get("_nativeWireFallbacks") - missed;
                var replayAfter = record ? replay.GetReplayStats() : default;
                var payloads = Get("_benchPayloads") - payloadCount;
                var buildMs = (Read("BenchBuildTime") - startBuild) * 1000.0 / Stopwatch.Frequency;
                var numTasks = Read("BenchTasks") - startTasks;
                var built = Read("BenchWireBuilt") - startBuilt;
                var degree = Read("BenchLimit") - startLimit;
                var native = (Read("BenchNative") - startNative) * 1000.0 / Stopwatch.Frequency;
                var parse = (Read("BenchParse") - startParse) * 1000.0 / Stopwatch.Frequency;
                var calls = Read("BenchCalls") - startCalls;
                var elapsed = (Read("BenchPlan") - startElapsed) * 1000.0 / Stopwatch.Frequency;
                var batches = Read("BenchVisible") - startBatches;
                if (advanced != count || successes != count || wire != count * clients || fallback != 0 || wireFallback != 0 ||
                    payloads != count * clients || replayAfter.Ticks - replayBefore.Ticks != count || !replay.IsRecording ||
                    calls != count * clients || batches <= 0 || (int)toggle.GetValue(null)! != variant || numTasks <= 0 || (n >= 0 && built != 140L * count) || degree != 4 * count)
                    throw new InvalidOperationException($"Coverage {advanced} {successes} {wire} {payloads} {replayAfter.Ticks - replayBefore.Ticks} {calls} delay={built} n={n} fallback={fallback} missing={wireFallback} level={degree/count}");
                process.Refresh();
                var age = (server.Timing.CurTime - origin).TotalSeconds;
                var online = players.Count(p=>p.Status==SessionStatus.InGame);
                if (online != clients)
                    throw new InvalidOperationException($"Inactive clients at n={n}: {online}");
                Console.WriteLine($"SWITCH age={age:F4} pool={System.Threading.ThreadPool.ThreadCount} rss={process.WorkingSet64} heap={GC.GetTotalMemory(false)} replaybytes={replayAfter.UncompressedSize} packed={replayAfter.Size} online={online} map={map} n={n} fewer={fewer} variant={variant} tasks={numTasks} delay={built} workers={degree/count} buildtime={buildMs/count:F5} native={native/count:F5} parse={parse/count:F5} ticks={advanced} wire={wire} payloads={payloads} calls={calls} batches={batches} scheduler={elapsed/count:F5} avg={times.Average():F5} cpu={cpuMs/count:F5} bytes={alloc/count} pauses={gcMs:F3} gen0={GC.CollectionCount(0)-gen0} gen2={GC.CollectionCount(2)-gen2} entities={em.Count<MetaDataComponent>()}");
                Console.WriteLine($"MICROS {string.Join(",", times.Select(t=>(int)Math.Round(t * 1000)))}");
            }
            await server.WaitPost(replay.StopRecording);
            await replay.WaitWriteTasks();
        }
        finally
        {
            PoolManager.Shutdown();
        }
    }
}
