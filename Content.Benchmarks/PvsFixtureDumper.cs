// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Content.IntegrationTests;
using Content.IntegrationTests.Pair;
using Content.Server.Mind;
using Content.Shared.Power;
using Content.Shared.Warps;
using Robust.Shared;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Serialization;
using Robust.Shared.Utility;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;

namespace Content.Benchmarks;

/// <summary>
/// Dumps real serialized GameState bytes for a tiny deterministic local scenario.
/// Uses reflection to reach internal PvsSystem methods; does not modify the engine.
/// </summary>
public static class PvsFixtureDumper
{
    private const string Map = "Maps/_Goobstation/box.yml";
    private const int PlayerCount = 2;

    public static async Task RunAsync(string outDir)
    {
#if !DEBUG
        ProgramShared.PathOffset = "";
#endif
        PoolManager.Startup();

        var pair = await PoolManager.GetServerClient(testContext: new ExternalTestContext("PvsFixture", StreamWriter.Null));
        try
        {
            var entMan = pair.Server.ResolveDependency<IEntityManager>();
            pair.Server.CfgMan.SetCVar(CVars.NetPVS, true);
            pair.Server.CfgMan.SetCVar(CVars.ThreadParallelCount, 0);
            pair.Server.CfgMan.SetCVar(CVars.NetPvsAsync, false);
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
            var spawn = spawns[0];

            var players = await pair.Server.AddDummySessions(PlayerCount);
            var sessionInternal = typeof(ICommonSession).Assembly.GetType("Robust.Shared.Player.ICommonSessionInternal")!;
            var setStatus = sessionInternal.GetMethod("SetStatus")!;
            foreach (var player in players)
                setStatus.Invoke(player, new object[] { SessionStatus.InGame });

            var playerUids = new List<EntityUid>();
            await pair.Server.WaitPost(() =>
            {
                var mind = pair.Server.System<MindSystem>();
                for (var i = 0; i < PlayerCount; i++)
                {
                    var uid = entMan.SpawnEntity("MobHuman", spawn);
                    pair.Server.ConsoleHost.ExecuteCommand($"setoutfit {entMan.GetNetEntity(uid)} CaptainGear");
                    mind.ControlMob(players[i].UserId, uid);
                    playerUids.Add(uid);
                }
            });

            // Initialize PVS data/chunks and session bookkeeping.
            pair.Server.PvsTick(players);
            pair.Server.PvsTick(players);

            // A shared entity with recipient-dependent UI state, so the two sessions cannot share
            // its EntityState. Only player 0 has BatteryUiKey open.
            EntityUid uiUid = default;
            await pair.Server.WaitPost(() =>
            {
                uiUid = entMan.SpawnEntity("MobHuman", spawn);
                var ui = entMan.EnsureComponent<UserInterfaceComponent>(uiUid);
                var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                var interfaces = (Dictionary<Enum, InterfaceData>)typeof(UserInterfaceComponent)
                    .GetField("Interfaces", flags)!
                    .GetValue(ui)!;
                interfaces[BatteryUiKey.Key] = new InterfaceData("Content.Client.Power.BatteryMenu", 10f, false);
                var actors = (Dictionary<Enum, HashSet<EntityUid>>)typeof(UserInterfaceComponent)
                    .GetField("Actors", flags)!
                    .GetValue(ui)!;
                actors[BatteryUiKey.Key] = new HashSet<EntityUid> { playerUids[0] };
            });

            // Pick deterministic entities near the spawn point and dirty their transforms.
            var spawnPos = transformSys.GetWorldPosition(entMan.GetComponent<TransformComponent>(playerUids[0]));
            var near = entMan.AllComponentsList<TransformComponent>()
                .Select(t => (t.Uid, t.Component, Pos: transformSys.GetWorldPosition(t.Component)))
                .Where(t => (t.Pos - spawnPos).LengthSquared() <= 6 * 6)
                .OrderBy(t => t.Uid)
                .Select(t => t.Uid)
                .ToList();

            // Always include the player mobs and recipient-dependent UI target;
            // limit the rest to keep the fixture small and stable.
            var dirtyUids = playerUids
                .Concat(new[] { uiUid })
                .Concat(near)
                .Distinct()
                .Take(12)
                .ToArray();

            await pair.Server.WaitPost(() =>
            {
                foreach (var uid in dirtyUids)
                    entMan.Dirty(uid, entMan.GetComponent<TransformComponent>(uid));
            });

            // --- Reflection into PvsSystem ---
            var pvsType = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("Robust.Server.GameStates.PvsSystem"))
                .FirstOrDefault(t => t != null)
                ?? throw new Exception("PvsSystem type not found");
            var sysMan = pair.Server.ResolveDependency<IEntitySystemManager>();
            var pvs = sysMan.GetEntitySystem(pvsType);
            var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            var cacheMethod = pvsType.GetMethod("CacheSessionData", flags)!;
            var beforeMethod = pvsType.GetMethod("BeforeSerializeStates", flags)!;
            var computeMethod = pvsType.GetMethod("ComputeSessionState", flags)!;
            var playerDataField = pvsType.GetField("PlayerData", flags)!;

            cacheMethod.Invoke(pvs, new object[] { players });
            beforeMethod.Invoke(pvs, null);

            var playerData = (IDictionary)playerDataField.GetValue(pvs)!;
            var serializer = pair.Server.ResolveDependency<IRobustSerializer>();

            Directory.CreateDirectory(outDir);
            var meta = new List<string>
            {
                $"map={Map}",
                $"players={PlayerCount}",
                $"cur_tick={pair.Server.Timing.CurTick}",
                $"dirty_uids={string.Join(',', dirtyUids.Select(u => u.Id))}",
                $"dirty_net_entities={string.Join(',', dirtyUids.Select(u => entMan.GetNetEntity(u).Id))}",
            };

            for (var i = 0; i < players.Length; i++)
            {
                var session = players[i];
                var pvsSession = playerData[session]!;
                var state = (GameState)computeMethod.Invoke(pvs, new[] { pvsSession })!;

                using var ms = new MemoryStream();
                serializer.SerializeDirect(ms, state);
                var bytes = ms.ToArray();
                var file = Path.Combine(outDir, $"session-{i}.bin");
                await File.WriteAllBytesAsync(file, bytes);

                var entityStates = state.EntityStates.Value?.ToList() ?? new List<EntityState>();
                var playerStates = state.PlayerStates.Value?.ToList() ?? new List<SessionState>();
                var deletions = state.EntityDeletions.Value?.ToList() ?? new List<NetEntity>();

                using var packMs = new MemoryStream();
                using (var w = new BinaryWriter(packMs, System.Text.Encoding.UTF8, leaveOpen: true))
                {
                    w.Write(System.Text.Encoding.ASCII.GetBytes("PVSFIX1\0"));
                    w.Write((uint)1); // format version
                    w.Write(state.FromSequence.Value);
                    w.Write(state.ToSequence.Value);
                    w.Write(state.LastProcessedInput);
                    w.Write((byte)(state.ForceSendReliably ? 1 : 0));

                    w.Write((uint)deletions.Count);
                    foreach (var del in deletions)
                        w.Write(del.Id);

                    w.Write((uint)entityStates.Count);
                    foreach (var es in entityStates)
                    {
                        using var fragMs = new MemoryStream();
                        serializer.Serialize(fragMs, es);
                        var frag = fragMs.ToArray();
                        w.Write((uint)frag.Length);
                        w.Write(frag);
                    }

                    w.Write((uint)playerStates.Count);
                    foreach (var ps in playerStates)
                    {
                        using var fragMs = new MemoryStream();
                        serializer.Serialize(fragMs, ps);
                        var frag = fragMs.ToArray();
                        w.Write((uint)frag.Length);
                        w.Write(frag);
                    }
                }
                await File.WriteAllBytesAsync(Path.Combine(outDir, $"session-{i}.pack"), packMs.ToArray());

                meta.Add($"session_{i}: entities={entityStates.Count}, players={playerStates.Count}, deletions={deletions.Count}, bytes={bytes.Length}, net_entity={entMan.GetNetEntity(session.AttachedEntity!.Value).Id}");
                Console.WriteLine($"session {i}: {bytes.Length} bytes, entities={entityStates.Count}, players={playerStates.Count}, deletions={deletions.Count}");
                if (bytes.Length >= 32)
                    Console.WriteLine("  first bytes: " + Convert.ToHexString(bytes.AsSpan(0, 32)));
            }

            await File.WriteAllLinesAsync(Path.Combine(outDir, "meta.txt"), meta);
            Console.WriteLine($"Wrote fixture to {Path.GetFullPath(outDir)}");
        }
        finally
        {
            try
            {
                await pair.DisposeAsync();
            }
            catch
            {
                // Ignore NUnit log assertions from test pair recycling in this throwaway fixture process.
            }
            PoolManager.Shutdown();
        }
    }
}
