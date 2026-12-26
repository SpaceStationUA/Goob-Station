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
using Content.Shared.Warps;
using Robust.Shared;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;

namespace Content.Benchmarks;

/// <summary>
/// Dumps a one-tick PVS planner snapshot: entity metadata, chunk contents, per-session input data
/// (visible chunks, vis mask, fromTick, budgets, PvsData state, forced viewer entities) and the
/// expected toSend list produced by the current PvsSystem.
/// Uses reflection only; does not modify the engine.
/// </summary>
public static class PvsPlannerFixtureDumper
{
    private const string Map = "Maps/_Goobstation/box.yml";
    private const int PlayerCount = 2;
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    public static async Task RunAsync(string outDir)
    {
#if !DEBUG
        ProgramShared.PathOffset = "";
#endif
        PoolManager.Startup();
        var pair = await PoolManager.GetServerClient(testContext: new ExternalTestContext("PvsPlannerFixture", StreamWriter.Null));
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

            // Initialize PVS data & chunks.
            pair.Server.PvsTick(players);
            pair.Server.PvsTick(players);

            var spawnPos = transformSys.GetWorldPosition(entMan.GetComponent<TransformComponent>(playerUids[0]));
            var dirtyUids = playerUids
                .Concat(entMan.AllComponentsList<TransformComponent>()
                    .Select(t => (t.Uid, t.Component, Pos: transformSys.GetWorldPosition(t.Component)))
                    .Where(t => (t.Pos - spawnPos).LengthSquared() <= 6 * 6)
                    .OrderBy(t => t.Uid)
                    .Select(t => t.Uid))
                .Distinct()
                .Take(12)
                .ToArray();

            await pair.Server.WaitPost(() =>
            {
                foreach (var uid in dirtyUids)
                    entMan.Dirty(uid, entMan.GetComponent<TransformComponent>(uid));
            });

            var pvsType = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("Robust.Server.GameStates.PvsSystem"))
                .FirstOrDefault(t => t != null)
                ?? throw new Exception("PvsSystem type not found");
            var sysMan = pair.Server.ResolveDependency<IEntitySystemManager>();
            var pvs = sysMan.GetEntitySystem(pvsType);

            var cacheMethod = pvsType.GetMethod("CacheSessionData", Flags)!;
            var beforeMethod = pvsType.GetMethod("BeforeSerializeStates", Flags)!;
            var updateMethod = pvsType.GetMethod("UpdateSession", Flags)!;
            var getStatesMethod = pvsType.GetMethod("GetEntityStates", Flags)!;
            var playerDataField = pvsType.GetField("PlayerData", Flags)!;
            var metadataMemory = pvsType.GetField("_metadataMemory", Flags)!.GetValue(pvs)!;
            var chunksObj = pvsType.GetField("_chunks", Flags)!.GetValue(pvs)!;
            var forceOverrideObj = pvsType.GetField("_cachedForceOverride", Flags)!.GetValue(pvs)!;
            var globalOverrideObj = pvsType.GetField("_cachedGlobalOverride", Flags)!.GetValue(pvs)!;
            var viewSize = (float)pvsType.GetField("_viewSize", Flags)!.GetValue(pvs)!;
            var chunkSizeField = pvsType.GetField("ChunkSize", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            var chunkSize = chunkSizeField != null ? Convert.ToSingle(chunkSizeField.GetRawConstantValue()) : 8f;

            cacheMethod.Invoke(pvs, new object[] { players });
            beforeMethod.Invoke(pvs, null);

            var playerData = (IDictionary)playerDataField.GetValue(pvs)!;
            var sessions = new List<object>();
            foreach (var p in players)
            {
                var pvsSession = playerData[p]!;
                updateMethod.Invoke(pvs, new[] { pvsSession });
                sessions.Add(pvsSession);
            }

            var curTick = pair.Server.Timing.CurTick;
            var chunkMap = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
            var chunkList = new List<object>();
            foreach (var pvsSession in sessions)
            {
                var chunks = (IEnumerable)GetField(pvsSession, "Chunks")!;
                foreach (var item in chunks)
                {
                    var chunk = GetTupleItem(item, "Item1")!;
                    if (!chunkMap.ContainsKey(chunk))
                    {
                        chunkMap[chunk] = chunkList.Count;
                        chunkList.Add(chunk);
                    }
                }
            }

            // Sort chunks deterministically by (root uid, chunk x, chunk y).
            chunkList = chunkList
                .OrderBy(c => GetChunkSortKey(c))
                .ToList();
            chunkMap.Clear();
            for (var i = 0; i < chunkList.Count; i++)
                chunkMap[chunkList[i]] = i;

            // Collect relevant entity indices.
            var indexSet = new SortedSet<int>();
            var chunkRecords = new List<(int MapIdx, int RootIdx, bool SameRootMap, int Lod0, List<int> Contents)>();
            foreach (var chunk in chunkList)
            {
                var mapEnt = GetField(chunk, "Map")!;
                var rootEnt = GetField(chunk, "Root")!;
                var mapMeta = GetField(mapEnt, "Comp")!;
                var rootMeta = GetField(rootEnt, "Comp")!;
                var mapOwner = GetField(mapEnt, "Owner")!;
                var rootOwner = GetField(rootEnt, "Owner")!;
                var mapIdx = GetPvsIndex(mapMeta);
                var rootIdx = GetPvsIndex(rootMeta);
                indexSet.Add(mapIdx);
                indexSet.Add(rootIdx);

                var contents = new List<int>();
                var contentsObj = (IEnumerable)GetField(chunk, "Contents")!;
                foreach (var ce in contentsObj)
                {
                    var ptr = GetField(ce, "Ptr")!;
                    var idx = GetPvsIndexValue(ptr);
                    contents.Add(idx);
                    indexSet.Add(idx);
                }

                var lodCounts = (int[])GetField(chunk, "LodCounts")!;
                var same = GetEntityUidId(mapOwner) == GetEntityUidId(rootOwner);
                chunkRecords.Add((mapIdx, rootIdx, same, lodCounts[0], contents));
            }

            // Global force / override entity lists.
            var forceIdx = ReadChunkEntityIndices(forceOverrideObj);
            var globalOverrideIdx = ReadChunkEntityIndices(globalOverrideObj);
            foreach (var idx in forceIdx) indexSet.Add(idx);
            foreach (var idx in globalOverrideIdx) indexSet.Add(idx);


            var pvsOverrideObj = pvsType.GetField("_pvsOverride", Flags)!.GetValue(pvs)!;
            var sessionOverridesObj = GetField(pvsOverrideObj, "SessionOverrides")!;
            var sessionOverridesDict = (IDictionary)sessionOverridesObj;

            // Per-session viewer forced chains (RecursivelyAddOverride: parents first, then entity),
            // plus session override roots resolved in the exact AddAllOverrides order.
            var sessionForced = new List<List<int>>();
            var sessionOverrideIdx = new List<List<int>>();
            foreach (var pvsSession in sessions)
            {
                var forced = new List<int>();
                var viewers = (Array)GetField(pvsSession, "Viewers")!;
                foreach (var viewer in viewers)
                {
                    var owner = GetField(viewer, "Owner")!;
                    var uid = GetEntityUidId(owner);
                    if (uid <= 0)
                        continue;
                    var chain = new List<EntityUid>();
                    var cur = new EntityUid(uid);
                    while (cur.Valid)
                    {
                        chain.Add(cur);
                        var xform = entMan.GetComponent<TransformComponent>(cur);
                        cur = xform.ParentUid;
                    }
                    chain.Reverse();
                    foreach (var c in chain)
                    {
                        var meta = entMan.GetComponent<MetaDataComponent>(c);
                        var idx = GetPvsIndex(meta);
                        forced.Add(idx);
                        indexSet.Add(idx);
                    }
                }
                sessionForced.Add(forced);

                var ov = new List<int>();
                var sessionObj = GetField(pvsSession, "Session")!;
                if (sessionOverridesDict.Contains(sessionObj))
                {
                    var mask = (int)GetField(pvsSession, "VisMask")!;
                    var uids = (IEnumerable)sessionOverridesDict[sessionObj]!;
                    foreach (var o in uids)
                    {
                        if (o is EntityUid uid)
                            CollectOverride(entMan, uid, mask, ov, true);
                    }
                }
                foreach (var idx in ov) indexSet.Add(idx);
                sessionOverrideIdx.Add(ov);
            }

            var entityIndices = indexSet.ToList();
            var metadataRecords = new List<(int Index, int NetEntity, uint LastModified, ushort VisMask, byte LifeStage, bool IsChunkEntity)>();
            var getMetaRef = GetRefMethod(metadataMemory.GetType());
            foreach (var idx in entityIndices)
            {
                var meta = getMetaRef.Invoke(metadataMemory, new object[] { idx })!;
                var netEntity = GetField(meta, "NetEntity")!;
                var lastMod = GetField(meta, "LastModifiedTick")!;
                var visMask = (ushort)GetField(meta, "VisMask")!;
                var lifeStage = Convert.ToByte(GetProp(meta, "LifeStage")!);
                var isChunk = (bool)GetProp(meta, "IsChunkEntity")!;
                metadataRecords.Add((
                    idx,
                    GetNetEntityId(netEntity),
                    GetGameTickValue(lastMod),
                    visMask,
                    lifeStage,
                    isChunk));
            }

            Directory.CreateDirectory(outDir);
            var metaLines = new List<string>
            {
                $"map={Map}",
                $"players={PlayerCount}",
                $"cur_tick={curTick.Value}",
                $"view_size={viewSize}",
                $"chunk_size={chunkSize}",
                $"entities={entityIndices.Count}",
                $"chunks={chunkList.Count}",
                $"force_overrides={forceIdx.Count}",
                $"global_overrides={globalOverrideIdx.Count}",
                $"dirty_uids={string.Join(',', dirtyUids.Select(u => u.Id))}",
            };

            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                w.Write(System.Text.Encoding.ASCII.GetBytes("PVSPLAN1"));
                w.Write((uint)1);
                w.Write(curTick.Value);
                w.Write(viewSize);
                w.Write(chunkSize);

                w.Write((uint)entityIndices.Count);
                foreach (var rec in metadataRecords)
                {
                    w.Write((uint)rec.Index);
                    w.Write((uint)rec.NetEntity);
                    w.Write(rec.LastModified);
                    w.Write(rec.VisMask);
                    w.Write(rec.LifeStage);
                    w.Write((byte)(rec.IsChunkEntity ? 1 : 0));
                    w.Write((byte)0);
                    w.Write((byte)0);
                }

                w.Write((uint)forceIdx.Count);
                foreach (var idx in forceIdx) w.Write((uint)idx);
                w.Write((uint)globalOverrideIdx.Count);
                foreach (var idx in globalOverrideIdx) w.Write((uint)idx);

                w.Write((uint)chunkRecords.Count);
                foreach (var rec in chunkRecords)
                {
                    w.Write((uint)rec.MapIdx);
                    w.Write((uint)rec.RootIdx);
                    w.Write((byte)(rec.SameRootMap ? 1 : 0));
                    w.Write((byte)0);
                    w.Write((byte)0);
                    w.Write((byte)0);
                    w.Write((uint)rec.Lod0);
                    w.Write((uint)rec.Contents.Count);
                    foreach (var idx in rec.Contents) w.Write((uint)idx);
                }

                w.Write((uint)sessions.Count);
                for (var si = 0; si < sessions.Count; si++)
                {
                    var pvsSession = sessions[si];

                    // Capture PvsData (per-entity delta state) BEFORE GetEntityStates mutates it.
                    var pvsData = new List<(int Index, uint LastSeen, uint LastLeftView, uint EntityLastAcked)>();
                    var dataMemory = GetField(pvsSession, "DataMemory")!;
                    var getDataRef = GetRefMethod(dataMemory.GetType());
                    foreach (var idx in entityIndices)
                    {
                        var data = getDataRef.Invoke(dataMemory, new object[] { idx })!;
                        pvsData.Add((
                            idx,
                            GetGameTickValue(GetField(data, "LastSeen")!),
                            GetGameTickValue(GetField(data, "LastLeftView")!),
                            GetGameTickValue(GetField(data, "EntityLastAcked")!)));
                    }

                    var visMask = (int)GetField(pvsSession, "VisMask")!;
                    var fromTick = GetGameTickValue(GetField(pvsSession, "FromTick")!);
                    var requestedFull = (bool)GetField(pvsSession, "RequestedFull")!;

                    var chunkInputs = new List<(int ChunkId, float Distance)>();
                    var chunks = (IEnumerable)GetField(pvsSession, "Chunks")!;
                    foreach (var item in chunks)
                    {
                        var chunk = GetTupleItem(item, "Item1")!;
                        var dist = Convert.ToSingle(GetTupleItem(item, "Item2"));
                        chunkInputs.Add((chunkMap[chunk], dist));
                    }

                    // Now run the real planner and read its result.
                    getStatesMethod.Invoke(pvs, new[] { pvsSession });

                    var budget = GetField(pvsSession, "Budget")!;
                    var newLimit = Convert.ToInt32(GetField(budget, "NewLimit")!);
                    var enterLimit = Convert.ToInt32(GetField(budget, "EnterLimit")!);

                    var expectedToSend = ReadPreviouslySent(pvsSession, curTick);

                    // sanity: all expected indices must be in entity table
                    var allMetaDiag = entMan.AllComponentsList<MetaDataComponent>();
                    foreach (var idx in expectedToSend)
                    {
                        if (!indexSet.Contains(idx))
                        {
                            var hit = allMetaDiag.FirstOrDefault(m => GetPvsIndex(m.Component) == idx);
                            var proto = hit.Component?.EntityPrototype?.ID ?? "?";
                            metaLines.Add($"WARN expected toSend index {idx} not in table (uid={hit.Uid.Id}, proto={proto})");
                        }
                    }

                    w.Write((uint)visMask);
                    w.Write(fromTick);
                    w.Write((byte)(requestedFull ? 1 : 0));
                    w.Write((byte)0);
                    w.Write((byte)0);
                    w.Write((byte)0);
                    w.Write(newLimit);
                    w.Write(enterLimit);

                    var forced = sessionForced[si];
                    w.Write((uint)forced.Count);
                    foreach (var idx in forced) w.Write((uint)idx);
                    var overrides = sessionOverrideIdx[si];
                    w.Write((uint)overrides.Count);
                    foreach (var idx in overrides) w.Write((uint)idx);

                    w.Write((uint)chunkInputs.Count);
                    foreach (var ci in chunkInputs)
                    {
                        w.Write((uint)ci.ChunkId);
                        w.Write(ci.Distance);
                    }

                    w.Write((uint)pvsData.Count);
                    foreach (var pd in pvsData)
                    {
                        w.Write((uint)pd.Index);
                        w.Write(pd.LastSeen);
                        w.Write(pd.LastLeftView);
                        w.Write(pd.EntityLastAcked);
                    }

                    w.Write((uint)expectedToSend.Count);
                    foreach (var idx in expectedToSend) w.Write((uint)idx);

                    metaLines.Add($"session_{si}: vis_mask={visMask} from_tick={fromTick} chunks={chunkInputs.Count} forced={forced.Count} overrides={overrides.Count} toSend={expectedToSend.Count} newLimit={newLimit} enterLimit={enterLimit}");
                }
            }

            await File.WriteAllBytesAsync(Path.Combine(outDir, "planner-0.pack"), ms.ToArray());
            await File.WriteAllLinesAsync(Path.Combine(outDir, "planner-meta.txt"), metaLines);
            Console.WriteLine(string.Join(Environment.NewLine, metaLines));
            Console.WriteLine($"Wrote planner fixture to {Path.GetFullPath(outDir)}");
        }
        finally
        {
            try
            {
                await pair.DisposeAsync();
            }
            catch
            {
                // ignore NUnit log assertions in throwaway fixture process
            }
            PoolManager.Shutdown();
        }
    }

    private static bool CollectOverride(IEntityManager entMan, EntityUid uid, int mask, List<int> outList, bool addChildren)
    {
        if (!entMan.TryGetComponent<TransformComponent>(uid, out var xform))
            return false;

        if (xform.ParentUid.IsValid() && !CollectOverride(entMan, xform.ParentUid, mask, outList, false))
            return false;

        if (!entMan.TryGetComponent<MetaDataComponent>(uid, out var meta))
            return false;

        if ((mask & meta.VisibilityMask) != meta.VisibilityMask)
            return false;

        outList.Add(GetPvsIndex(meta));

        if (addChildren)
            CollectChildren(entMan, xform, mask, outList);

        return true;
    }

    private static void CollectChildren(IEntityManager entMan, TransformComponent xform, int mask, List<int> outList)
    {
        var children = (IEnumerable)typeof(TransformComponent).GetField("_children", Flags)!.GetValue(xform)!;
        foreach (var childObj in children)
        {
            if (childObj is not EntityUid child)
                continue;
            if (!entMan.TryGetComponent<TransformComponent>(child, out var childXform))
                continue;
            if (!entMan.TryGetComponent<MetaDataComponent>(child, out var meta))
                continue;
            if ((mask & meta.VisibilityMask) != meta.VisibilityMask)
                continue;

            outList.Add(GetPvsIndex(meta));
            CollectChildren(entMan, childXform, mask, outList);
        }
    }

    private static MethodInfo GetRefMethod(Type type)
    {
        return type.GetMethods(Flags).First(m =>
            m.Name == "GetRef" && !m.IsGenericMethod && m.GetParameters().Length == 1 &&
            m.GetParameters()[0].ParameterType == typeof(int));
    }

    private static object? GetField(object obj, string name)
    {
        var type = obj.GetType();
        var f = type.GetField(name, Flags);
        if (f == null)
            throw new MissingFieldException(type.FullName, name);
        return f.GetValue(obj);
    }

    private static object? GetProp(object obj, string name)
    {
        var type = obj.GetType();
        var p = type.GetProperty(name, Flags);
        if (p == null)
            throw new MissingMemberException(type.FullName, name);
        return p.GetValue(obj);
    }

    private static object? GetTupleItem(object tuple, string fieldName)
    {
        return tuple.GetType().GetField(fieldName)!.GetValue(tuple);
    }

    private static int GetPvsIndex(object meta)
    {
        // MetaDataComponent.PvsData (internal field) -> PvsIndex -> Index.
        var pvsData = meta.GetType().GetField("PvsData", Flags)!.GetValue(meta)!;
        return GetPvsIndexValue(pvsData);
    }

    private static int GetPvsIndexValue(object pvsIndex)
    {
        var prop = pvsIndex.GetType().GetProperty("Index", Flags);
        if (prop != null)
            return (int)prop.GetValue(pvsIndex)!;
        var field = pvsIndex.GetType().GetField("Index", Flags)
                    ?? pvsIndex.GetType().GetField("<Index>k__BackingField", Flags);
        return (int)field!.GetValue(pvsIndex)!;
    }

    private static int GetEntityUidId(object entityUid) => (int)GetField(entityUid, "Id")!;

    private static int GetNetEntityId(object netEntity) => (int)GetField(netEntity, "Id")!;

    private static uint GetGameTickValue(object gameTick) => (uint)GetField(gameTick, "Value")!;

    private static List<int> ReadChunkEntityIndices(object listObj)
    {
        var result = new List<int>();
        foreach (var ce in (IEnumerable)listObj)
        {
            var ptr = GetField(ce, "Ptr")!;
            result.Add(GetPvsIndexValue(ptr));
        }
        return result;
    }

    private static List<int> ReadPreviouslySent(object pvsSession, GameTick tick)
    {
        var result = new List<int>();
        var prev = GetField(pvsSession, "PreviouslySent")!;
        var tryGet = prev.GetType().GetMethod("TryGetValue", Flags, null, new[] { typeof(GameTick), typeof(List<>).MakeGenericType(prev.GetType().GetGenericArguments()[1].IsGenericType ? prev.GetType().GetGenericArguments()[1].GetGenericArguments()[0] : typeof(object)).MakeByRefType() }, null);
        // Simpler: use the generic method by name; out param type is List<PvsIndex>.
        tryGet = prev.GetType().GetMethods(Flags).First(m => m.Name == "TryGetValue" && m.GetParameters().Length == 2);
        var args = new object?[] { tick, null };
        var ok = (bool)tryGet.Invoke(prev, args)!;
        if (!ok || args[1] == null)
            return result;
        foreach (var ptr in (IEnumerable)args[1]!)
            result.Add(GetPvsIndexValue(ptr));
        return result;
    }

    private static string GetChunkSortKey(object chunk)
    {
        var location = GetField(chunk, "Location")!;
        var uidObj = GetProp(location, "Uid") ?? GetField(location, "Uid")!;
        var uid = GetEntityUidId(uidObj);
        var indices = GetProp(location, "Indices") ?? GetField(location, "Indices")!;
        var x = Convert.ToInt32(GetField(indices, "X") ?? GetProp(indices, "X")!);
        var y = Convert.ToInt32(GetField(indices, "Y") ?? GetProp(indices, "Y")!);
        return $"{uid:D10}:{x:D6}:{y:D6}";
    }
}
