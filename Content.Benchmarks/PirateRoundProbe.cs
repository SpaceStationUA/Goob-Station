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
        const int count = 5400;
        const int warm = 1800;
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
            for (var i = 0; i < warm; ++i)
                await Tick();
            void Drain() => pvsType.GetMethod("WaitSendTask", flags)!.Invoke(pvs, null);
            await server.WaitPost(Drain);
            var payloadCount = Get("_benchPayloads");
            Console.WriteLine($"CONFIG async={cfg.GetCVar(CVars.NetPvsAsync)} level={cfg.GetCVar(CVars.NetPvsCompressLevel)} payloads={payloadCount}");
            Console.WriteLine($"ROUND-WARM entities={em.Count<MetaDataComponent>()} sessions={players.Count(p=>p.Status==SessionStatus.InGame)} replay={replay.IsRecording} native={Get("_nativeCutoverTicks")} wire={Get("_nativeWireAssembledSessions")}");
            if (pvsType.GetField("_nativeVisibilityJob", flags)!.GetValue(pvs) == null)
                throw new InvalidOperationException("No parallel visibility commit during warmup");
            var ticks = Get("_nativeCutoverTicks");
            var fb = Get("_nativeCutoverFallbacks");
            var assembled = Get("_nativeWireAssembledSessions");
            var missed = Get("_nativeWireFallbacks");
            var startTick = server.Timing.CurTick.Value;
            var replayBefore = record ? replay.GetReplayStats() : default;
            var times = new double[count];
            using var process = Process.GetCurrentProcess();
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
            Console.WriteLine($"ROUND-COUNTS build={build} ticks={advanced} native={successes} fallbacks={fallback} wire={wire} missing={wireFallback} entities={em.Count<MetaDataComponent>()} replayticks={replayAfter.Ticks-replayBefore.Ticks} replaybytes={replayAfter.UncompressedSize} zipped={replayAfter.Size}");
            if (Math.Min(Environment.ProcessorCount, parallel.ParallelProcessCount) != limit ||
                pvsType.GetField("_nativeVisibilityJob", flags)!.GetValue(pvs) == null)
                throw new InvalidOperationException("Parallel setting changed during run");
            var payloads = Get("_benchPayloads") - payloadCount;
            Console.WriteLine($"PAYLOADS count={payloads} expected={count * clients}");
            if (payloads != count * clients)
                throw new InvalidOperationException("Dummy compression coverage");
            for (int w=0;w<3;w++)
            {
                var block=times.AsSpan(w*1800,1800).ToArray();
                Array.Sort(block);
                Console.WriteLine($"WINDOW index={w} avg={block.Average():F4} p50={block[899]:F4} p95={block[1709]:F4} p99={block[1781]:F4} overbudget={block.Count(t=>t>1000d/45)}");
            }
            Array.Sort(times);
            Console.WriteLine($"ROUND-PERF map={map} build={build} replay={record} avg={times.Average():F4} p50={times[count/2-1]:F4} p95={times[count*95/100-1]:F4} p99={times[count*99/100-1]:F4} max={times[^1]:F3} cpu={cpuMs/count:F4} bytes={alloc/count} pauses={gcMs:F2} gen0={GC.CollectionCount(0)-gen0} gen2={GC.CollectionCount(2)-gen2} overbudget={times.Count(t=>t>1000d/45)}");
            if (record)
            {
                await server.WaitPost(replay.StopRecording);
                await replay.WaitWriteTasks();
                if (replayAfter.Ticks - replayBefore.Ticks != count || replayAfter.UncompressedSize == 0)
                    throw new InvalidOperationException("Replay did not advance");
            }
            if (advanced != count || successes != count || wire != count * clients || fallback != 0 || wireFallback != 0)
                throw new InvalidOperationException("Check PVS coverage before using results");
        }
        finally
        {
            PoolManager.Shutdown();
        }
    }
}
