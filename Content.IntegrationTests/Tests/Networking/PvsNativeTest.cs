// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Content.Goobstation.Shared.Virology;
using Content.Pirate.Shared.AlertLevel;
using Content.Server.Mind;
using Content.Shared.Power;
using Content.Shared.Warps;
using NUnit.Framework;
using Robust.Server.GameStates;
using Robust.Shared;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Log;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Serialization;
using Robust.Shared.Threading;
using Robust.Shared.Timing;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests.Networking;

[TestFixture]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public sealed class PvsNativeTest
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const int StubPartialFailure = 1;
    private const int StubRequireOver64KiB = 2;
    private const int StubTwoSessions = 3;
    private const int StubInvalidIndex = 4;
    private const int StubOverflowCount = 5;
    private const int StubOversizedResult = 6;
    private const int StubFullMissingState = 7;
    private const int StubFullWithDelta = 8;
    private const int StubUnexpectedFull = 9;
    private const int StubValidFull = 10;
    private const int StubEnteringMissingState = 11;
    private const int StubEnteringWithDelta = 12;
    private const int StubDuplicateIndex = 13;
    private const int StubAssembleFailure = 1;

    private int _stubIndex;
    private int _stubFromTick;
    private int _stubMode;
    private int _stubCalls;
    private int _stubAssembleMode;
    private PlanDirectDelegate? _planDirectDelegate;
    private AssembleDirectDelegate? _assembleDirectDelegate;

    [Test]
    public async Task TestUiEntityStateIsNeverShared()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, DummyTicker = false });
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        EntityUid plain = default;
        EntityUid withUi = default;
        await server.WaitPost(() =>
        {
            plain = server.EntMan.SpawnAtPosition("Crowbar", map.GridCoords);
            withUi = server.EntMan.SpawnAtPosition("Crowbar", map.GridCoords);
            server.EntMan.EnsureComponent<UserInterfaceComponent>(withUi);
        });

        var (pvs, pvsType) = GetPvs(server);
        var canShare = pvsType.GetMethod("CanShareNativeEntityState", Flags)!;
        var plainMeta = server.EntMan.GetComponent<MetaDataComponent>(plain);
        var uiMeta = server.EntMan.GetComponent<MetaDataComponent>(withUi);

        Assert.That(canShare.Invoke(pvs, new object[] { plain, plainMeta }), Is.True);
        Assert.That(canShare.Invoke(pvs, new object[] { withUi, uiMeta }), Is.False);

        await pair.CleanReturnAsync();
    }

    // Pirate: a stale server-only reference must never be converted to a network entity.
    [Test]
    public async Task TestSwabSampleDoesNotEnterPvs()
    {
        var libPath = GetNativeLibPath();
        if (libPath == null)
            Assert.Ignore("Set PVS_CORE_LIB to libpvs_core to run the native PVS test.");

        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, DummyTicker = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var players = await SetupDummyPlayers(server, map, 4);

        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var swab = em.SpawnAtPosition("DiseaseSwab", map.GridCoords);
            var sample = em.SpawnEntity(null, map.GridCoords);
            var data = em.GetComponent<DiseaseSwabComponent>(swab);
            data.DiseaseUid = sample;
            em.DeleteEntity(sample);
            foreach (var (_, component) in em.GetNetComponents(swab))
                Assert.That(component, Is.Not.SameAs(data));
            server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNativeLib, libPath!);
            server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNative, 2);
        });

        var (pvs, pvsType) = GetPvs(server);
        var cutover = pvsType.GetField("_nativeCutoverTicks", Flags)!;
        var before = (int)cutover.GetValue(pvs)!;
        server.PvsTick(players);
        Assert.That((int)cutover.GetValue(pvs)!, Is.EqualTo(before + 1));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TestPartialNativePlanningFailureFallsBackAndKeepsDeletionHistory()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, DummyTicker = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var players = await SetupDummyPlayers(server, map, 4);

        server.PvsTick(players);
        server.PvsTick(players);

        EntityUid victim = default;
        NetEntity victimNet = default;
        await server.WaitPost(() => victim = server.EntMan.SpawnAtPosition("MobHuman", map.GridCoords));
        server.PvsTick(players);
        await server.WaitPost(() =>
        {
            victimNet = server.EntMan.GetNetEntity(victim);
            server.EntMan.DeleteEntity(victim);
        });

        var (pvs, pvsType) = GetPvs(server);
        InstallPlanDirectStub(pvs, pvsType, StubPartialFailure);
        try
        {
            await server.WaitPost(() => server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNative, 2));

            var cutoverTicksField = pvsType.GetField("_nativeCutoverTicks", Flags)!;
            var fallbackField = pvsType.GetField("_nativeCutoverFallbacks", Flags)!;
            var deletedEntitiesField = pvsType.GetField("_deletedEntities", Flags)!;
            var playerDataField = pvsType.GetField("PlayerData", Flags)!;

            var cutoverBefore = (int)cutoverTicksField.GetValue(pvs)!;
            var fallbackBefore = (int)fallbackField.GetValue(pvs)!;
            var deletedBefore = ((ICollection)deletedEntitiesField.GetValue(pvs)!).Count;
            Assert.That(deletedBefore, Is.GreaterThan(0));

            Volatile.Write(ref _stubCalls, 0);
            var pvsLog = (ISawmill)pvsType.GetProperty("Log", Flags)!.GetValue(pvs)!;
            var oldLogLevel = pvsLog.Level;
            pvsLog.Level = LogLevel.Fatal;
            try
            {
                Assert.DoesNotThrow(() => server.PvsTick(players));
            }
            finally
            {
                pvsLog.Level = oldLogLevel;
            }

            Assert.That((int)fallbackField.GetValue(pvs)!, Is.EqualTo(fallbackBefore + 1));
            Assert.That((int)cutoverTicksField.GetValue(pvs)!, Is.EqualTo(cutoverBefore));

            var deleted = (IEnumerable)deletedEntitiesField.GetValue(pvs)!;
            var stillHasVictim = false;
            foreach (var netEnt in deleted)
            {
                if (netEnt.Equals(victimNet))
                {
                    stillHasVictim = true;
                    break;
                }
            }
            Assert.That(stillHasVictim, Is.True, "Fallback tick cleared pending deletion history.");

            var playerData = (IDictionary)playerDataField.GetValue(pvs)!;
            foreach (var player in players)
                AssertSessionCleaned(playerData[player]!);

            // Next tick must work after the failed cutover attempt.
            EntityUid replacement = default;
            await server.WaitPost(() =>
            {
                replacement = server.EntMan.SpawnAtPosition("MobHuman", map.GridCoords);
                server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNative, 0);
            });
            Volatile.Write(ref _stubMode, 0);
            Assert.DoesNotThrow(() => server.PvsTick(players));
            foreach (var player in players)
                AssertSessionCleaned(playerData[player]!);
            Assert.That(server.EntMan.Deleted(replacement), Is.False);
        }
        finally
        {
            ResetNativeStub(pvs, pvsType);
        }

        await pair.CleanReturnAsync();
    }

    [TestCase(StubTwoSessions)]
    [TestCase(StubInvalidIndex)]
    [TestCase(StubOverflowCount)]
    [TestCase(StubOversizedResult)]
    [TestCase(StubFullMissingState)]
    [TestCase(StubFullWithDelta)]
    [TestCase(StubUnexpectedFull)]
    [TestCase(StubValidFull)]
    [TestCase(StubEnteringMissingState)]
    [TestCase(StubEnteringWithDelta)]
    [TestCase(StubDuplicateIndex)]
    public async Task TestNativeFailureRetriesBothSessionsBeforeUpdatingHistory(int mode)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, DummyTicker = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var players = await SetupDummyPlayers(server, map, 2);
        var (pvs, pvsType) = GetPvs(server);
        var playerData = (IDictionary)pvsType.GetField("PlayerData", Flags)!.GetValue(pvs)!;
        var forceSerialize = pvsType.GetField("ForceSerializeForBenchmarks", Flags)!;
        var wireHook = pvsType.GetField("WireBytesTestHook", Flags)!;
        var fallbacks = pvsType.GetField("_nativeCutoverFallbacks", Flags)!;
        var before = (int)fallbacks.GetValue(pvs)!;
        var log = (ISawmill)pvsType.GetProperty("Log", Flags)!.GetValue(pvs)!;
        var oldLevel = log.Level;
        var nativeStreams = new List<MemoryStream>();
        var retried = new ConcurrentDictionary<ICommonSession, byte>();

        object GetIndex(EntityUid uid)
        {
            var meta = server.EntMan.GetComponent<MetaDataComponent>(uid);
            return typeof(MetaDataComponent).GetField("PvsData", Flags)!.GetValue(meta)!;
        }

        EntityUid expanded = default;
        void OnWireBytes(ICommonSession player, ReadOnlyMemory<byte> bytes)
        {
            if ((int)fallbacks.GetValue(pvs)! != before)
            {
                retried.TryAdd(player, 0);
                return;
            }

            // Two sessions use the sequential native batch. Fail only after both streams exist.
            var session = playerData[player]!;
            nativeStreams.Add((MemoryStream)session.GetType().GetField("StateStream", Flags)!.GetValue(session)!);
            // Simulate an expansion that would be lost if the retry queried the session again.
            if (mode == StubTwoSessions)
            {
                session.GetType().GetField("NativeExpand", Flags)!.SetValue(session,
                    new ExpandPvsEvent(player, -1) { Entities = [expanded] });
            }

            if (nativeStreams.Count == 2)
                throw new InvalidOperationException("Injected native finalization failure.");
        }

        EntityUid leaving = default;
        EntityUid entering = default;
        await server.WaitPost(() => leaving = server.EntMan.SpawnAtPosition("Crowbar", map.GridCoords));
        _stubFromTick = (int)server.Timing.CurTick.Value; // Dummy sessions acknowledge this tick.
        server.PvsTick(players);
        var oldIndex = GetIndex(leaving);
        var requestFull = mode is StubFullMissingState or StubFullWithDelta or StubValidFull;
        await server.WaitPost(() =>
        {
            if (requestFull)
                pvsType.GetMethod("ForceFullState", Flags)!.Invoke(pvs, new[] { playerData[players[1]] });
            server.System<SharedTransformSystem>().SetCoordinates(leaving, map.GridCoords.Offset(new Vector2(250f, 0f)));
            entering = server.EntMan.SpawnAtPosition("Crowbar", map.GridCoords);
            if (mode == StubTwoSessions)
                expanded = server.EntMan.SpawnAtPosition("Crowbar", map.GridCoords.Offset(new Vector2(250f, 0f)));
            server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNative, 2);
        });
        var newIndex = GetIndex(entering);
        var index = newIndex.GetType().GetProperty("Index")!;
        _stubIndex = (int)index.GetValue(newIndex)!;
        InstallPlanDirectStub(pvs, pvsType, mode);
        try
        {
            forceSerialize.SetValue(pvs, true);
            wireHook.SetValue(pvs, (Action<ICommonSession, ReadOnlyMemory<byte>>)OnWireBytes);
            log.Level = LogLevel.Fatal;
            var tick = server.Timing.CurTick;
            server.PvsTick(players);
            log.Level = oldLevel;

            Assert.That((int)fallbacks.GetValue(pvs)!, Is.EqualTo(before + 1));
            Assert.That(nativeStreams, Has.Count.EqualTo(mode is StubTwoSessions or StubValidFull ? 2 : 0));
            foreach (var stream in nativeStreams)
                Assert.That(stream.CanRead, Is.False, "An abandoned native stream was not disposed.");

            foreach (var player in players)
            {
                Assert.That(retried.ContainsKey(player), Is.True);
                var session = playerData[player]!;
                AssertSessionCleaned(session);
                var sent = GetSentIndices(session, tick);
                Assert.That(sent.Contains(newIndex), Is.True, "The failed attempt changed LastSeen before retry.");
                Assert.That(sent.Contains(oldIndex), Is.False);
                if (mode == StubTwoSessions)
                    Assert.That(sent.Contains(GetIndex(expanded)), Is.True, "Managed retry dropped the expansion.");
                // ForceFullState intentionally discards the previous visibility history.
                if (requestFull && player == players[1])
                    continue;
                var oldData = GetVisibilityData(session, oldIndex);
                Assert.That(oldData.GetType().GetField("LastLeftView", Flags)!.GetValue(oldData), Is.EqualTo(tick));
            }

            wireHook.SetValue(pvs, null);
            if (mode == StubDuplicateIndex && GetNativeLibPath() is { } libPath)
            {
                // Pirate: use the real planner on the next tick, reusing the failed session's mask.
                ResetNativeStub(pvs, pvsType);
                await server.WaitPost(() => server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNativeLib, libPath));
                var ticks = pvsType.GetField("_nativeCutoverTicks", Flags)!;
                var ticksBefore = (int)ticks.GetValue(pvs)!;
                server.PvsTick(players);
                Assert.That((int)ticks.GetValue(pvs)!, Is.EqualTo(ticksBefore + 1));
                Assert.That((int)fallbacks.GetValue(pvs)!, Is.EqualTo(before + 1));
            }

            await server.WaitPost(() => server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNative, 0));
            server.PvsTick(players);
        }
        finally
        {
            log.Level = oldLevel;
            forceSerialize.SetValue(pvs, false);
            wireHook.SetValue(pvs, null);
            ResetNativeStub(pvs, pvsType);
        }

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TestNativeOutputBufferGrowsPast64KiB()
    {
        // Pirate: the growth assertion requires cold buffers, even after a large view reused the pool.
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, DummyTicker = true, Fresh = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var players = await SetupDummyPlayers(server, map, 4);
        server.PvsTick(players);

        var (pvs, pvsType) = GetPvs(server);
        InstallPlanDirectStub(pvs, pvsType, StubRequireOver64KiB);
        try
        {
            await server.WaitPost(() => server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNative, 2));

            var cutoverTicksField = pvsType.GetField("_nativeCutoverTicks", Flags)!;
            var fallbackField = pvsType.GetField("_nativeCutoverFallbacks", Flags)!;
            var cutoverBefore = (int)cutoverTicksField.GetValue(pvs)!;
            var fallbackBefore = (int)fallbackField.GetValue(pvs)!;
            Volatile.Write(ref _stubCalls, 0);

            Assert.DoesNotThrow(() => server.PvsTick(players));
            Assert.That((int)cutoverTicksField.GetValue(pvs)!, Is.EqualTo(cutoverBefore + 1));
            Assert.That((int)fallbackField.GetValue(pvs)!, Is.EqualTo(fallbackBefore));
            Assert.That(Volatile.Read(ref _stubCalls), Is.GreaterThanOrEqualTo(16),
                "Each parallel session should grow 16 -> 32 -> 64 -> 128 KiB.");
        }
        finally
        {
            ResetNativeStub(pvs, pvsType);
        }

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TestNativeLoaderRetriesAfterConfigChange()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, DummyTicker = true, Dirty = true });
        var server = pair.Server;
        var (pvs, pvsType) = GetPvs(server);

        var attemptedField = pvsType.GetField("_nativeInitAttempted", Flags)!;
        try
        {
            ResetNativeStub(pvs, pvsType);
            var path1 = Path.Combine(Path.GetTempPath(), $"pvs-native-missing-{Guid.NewGuid():N}.so");
            var path2 = Path.Combine(Path.GetTempPath(), $"pvs-native-missing-{Guid.NewGuid():N}.so");

            await server.WaitPost(() =>
            {
                server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNative, 0);
                server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNativeLib, path1);
            });

            // Simulate a previous failed load; changing the path must clear the retry gate.
            attemptedField.SetValue(pvs, true);
            await server.WaitPost(() => server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNativeLib, path2));
            Assert.That((bool)attemptedField.GetValue(pvs)!, Is.False,
                "Changing the library path should allow a new load attempt.");

            // Simulate another failure; re-enabling the mode must clear the retry gate.
            attemptedField.SetValue(pvs, true);
            await server.WaitPost(() => server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNative, 1));
            Assert.That((bool)attemptedField.GetValue(pvs)!, Is.False,
                "Re-enabling native mode should allow a new load attempt.");
        }
        finally
        {
            ResetNativeStub(pvs, pvsType);
        }

        await pair.CleanReturnAsync();
    }

    private static string? GetNativeLibPath()
    {
        var libPath = Environment.GetEnvironmentVariable("PVS_CORE_LIB");
        if (string.IsNullOrEmpty(libPath) || !File.Exists(libPath))
        {
            var libName = OperatingSystem.IsLinux() ? "libpvs_core.so" : "libpvs_core.dylib";
            var local = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory,
                "..", "..", "Tools", "native", "pvs-core", libName));
            if (File.Exists(local))
                libPath = local;
        }
        return string.IsNullOrEmpty(libPath) || !File.Exists(libPath) ? null : libPath;
    }

    [Test]
    public async Task TestUiStateNotSharedAcrossSessionOrdersCutover()
    {
        var libPath = GetNativeLibPath();
        if (libPath == null)
            Assert.Ignore("Set PVS_CORE_LIB to libpvs_core to run the native cutover UI cache test.");

        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, DummyTicker = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var players = await SetupDummyPlayers(server, map, 2);
        var player0Actor = players[0].AttachedEntity!.Value;
        var player0Net = server.EntMan.GetNetEntity(player0Actor);

        await server.WaitPost(() =>
        {
            server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNative, 2);
            server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNativeLib, libPath);
        });

        var (pvs, pvsType) = GetPvs(server);
        var hookField = pvsType.GetField("GameStateTestHook", Flags)!;
        var captures = new ConcurrentQueue<(int Session, int Target, string StateType, int[] Actors)>();
        var sessionIndex = new Dictionary<ICommonSession, int>
        {
            [players[0]] = 0,
            [players[1]] = 1,
        };

        void Capture(ICommonSession session, GameState state)
        {
            if (!sessionIndex.TryGetValue(session, out var si))
                return;
            var states = state.EntityStates.Value;
            if (states == null)
                return;
            foreach (var es in states)
            {
                if (es.NetEntity.Id != _uiTargetNet)
                    continue;
                var changes = es.ComponentChanges.Value;
                if (changes == null)
                    continue;
                foreach (var change in changes)
                {
                    if (change.State == null)
                        continue;
                    var typeName = change.State.GetType().Name;
                    if (!typeName.Contains("UserInterface"))
                        continue;
                    var actorsField = change.State.GetType().GetField("Actors", Flags)!;
                    var actorsMap = (IDictionary?)actorsField.GetValue(change.State);
                    var actorIds = new List<int>();
                    if (actorsMap != null)
                    {
                        foreach (DictionaryEntry entry in actorsMap)
                        {
                            foreach (var netEnt in (IEnumerable)entry.Value!)
                                actorIds.Add(((NetEntity)netEnt).Id);
                        }
                    }
                    captures.Enqueue((si, es.NetEntity.Id, typeName, actorIds.ToArray()));
                }
            }
        }

        hookField.SetValue(pvs, (Action<ICommonSession, GameState>)Capture);

        EntityUid target = default;
        await server.WaitPost(() =>
        {
            target = server.EntMan.SpawnAtPosition("Crowbar", map.GridCoords);
            SetupUiTarget(server, target, player0Actor);
            _uiTargetNet = server.EntMan.GetNetEntity(target).Id;
        });

        try
        {
            // First target is created and sent with players[0] processed first (full state, cache cold).
            server.PvsTick(new[] { players[0], players[1] });
            AssertUiCapture(captures, expectedP0Actor: player0Net.Id, "UserInterfaceComponentState");

            // Second target is created and sent with players[1] processed first (full state, reverse order).
            EntityUid target2 = default;
            await server.WaitPost(() =>
            {
                target2 = server.EntMan.SpawnAtPosition("Crowbar", map.GridCoords);
                SetupUiTarget(server, target2, player0Actor);
                _uiTargetNet = server.EntMan.GetNetEntity(target2).Id;
            });
            server.PvsTick(new[] { players[1], players[0] });
            AssertUiCapture(captures, expectedP0Actor: player0Net.Id, "UserInterfaceComponentState");

            // Advance FromTick beyond the UI component creation tick so component updates use delta states.
            server.PvsTick(new[] { players[0], players[1] });
            captures.Clear();

            // Dirty actors and test delta states in both session orders.
            await server.WaitPost(() =>
            {
                var ui = server.EntMan.GetComponent<UserInterfaceComponent>(target2);
                server.EntMan.DirtyField(target2, ui, nameof(UserInterfaceComponent.Actors));
            });
            server.PvsTick(new[] { players[1], players[0] });
            AssertUiCapture(captures, expectedP0Actor: player0Net.Id, "UserInterfaceActorsDeltaState");

            await server.WaitPost(() =>
            {
                _uiTargetNet = server.EntMan.GetNetEntity(target).Id;
                var ui = server.EntMan.GetComponent<UserInterfaceComponent>(target);
                server.EntMan.DirtyField(target, ui, nameof(UserInterfaceComponent.Actors));
            });
            server.PvsTick(new[] { players[0], players[1] });
            AssertUiCapture(captures, expectedP0Actor: player0Net.Id, "UserInterfaceActorsDeltaState");
        }
        finally
        {
            hookField.SetValue(pvs, null);
        }

        await pair.CleanReturnAsync();
    }

    private int _uiTargetNet = -1;

    private static void SetupUiTarget(RobustIntegrationTest.ServerIntegrationInstance server, EntityUid target, EntityUid actor)
    {
        var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var ui = server.EntMan.EnsureComponent<UserInterfaceComponent>(target);
        var interfaces = (Dictionary<Enum, InterfaceData>)typeof(UserInterfaceComponent)
            .GetField("Interfaces", flags)!
            .GetValue(ui)!;
        interfaces[BatteryUiKey.Key] = new InterfaceData("Content.Client.Power.BatteryMenu", 10f, false);
        var actors = (Dictionary<Enum, HashSet<EntityUid>>)typeof(UserInterfaceComponent)
            .GetField("Actors", flags)!
            .GetValue(ui)!;
        actors[BatteryUiKey.Key] = new HashSet<EntityUid> { actor };
        server.EntMan.DirtyField(target, ui, nameof(UserInterfaceComponent.Actors));
    }

    private static void AssertUiCapture(
        ConcurrentQueue<(int Session, int Target, string StateType, int[] Actors)> captures,
        int expectedP0Actor,
        string expectedType)
    {
        var captured = new List<(int Session, string StateType, int[] Actors)>();
        while (captures.TryDequeue(out var entry))
            captured.Add((entry.Session, entry.StateType, entry.Actors));

        Assert.That(captured, Has.Count.EqualTo(2), "Expected UI state for both sessions.");
        foreach (var row in captured)
        {
            Assert.That(row.StateType, Is.EqualTo(expectedType));
            if (row.Session == 0)
                Assert.That(row.Actors, Is.EqualTo(new[] { expectedP0Actor }));
            else
                Assert.That(row.Actors, Is.Empty, "Player 1 must not receive player 0's UI actors.");
        }
    }

    [Test]
    public async Task TestNativeDirectShadowParityAcrossLeaveAndReEntry()
    {
        var libPath = GetNativeLibPath();
        if (libPath == null)
            Assert.Ignore("Set PVS_CORE_LIB to libpvs_core to run the native direct shadow parity test.");

        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, DummyTicker = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var players = await SetupDummyPlayers(server, map, 4);

        await server.WaitPost(() =>
        {
            server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNative, 1);
            server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNativeLib, libPath!);
            server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNativeShadowSessions, 0);
        });

        var (pvs, pvsType) = GetPvs(server);
        var directChecksField = pvsType.GetField("_nativeDirectShadowChecks", Flags)!;
        var directMismatchesField = pvsType.GetField("_nativeDirectShadowMismatches", Flags)!;
        var wireChecksField = pvsType.GetField("_nativeWireShadowChecks", Flags)!;
        var wireMismatchesField = pvsType.GetField("_nativeWireShadowMismatches", Flags)!;

        EntityUid item = default;
        await server.WaitPost(() => item = server.EntMan.SpawnAtPosition("Crowbar", map.GridCoords));
        for (var i = 0; i < 3; i++)
            server.PvsTick(players);

        // Move the item out of PVS and back to exercise leave/re-entry actions and LastSeen transitions.
        var far = new EntityCoordinates(map.MapUid, new System.Numerics.Vector2(5000, 5000));
        await server.WaitPost(() => server.System<SharedTransformSystem>().SetCoordinates(item, far));
        for (var i = 0; i < 3; i++)
            server.PvsTick(players);
        await server.WaitPost(() => server.System<SharedTransformSystem>().SetCoordinates(item, map.GridCoords));
        for (var i = 0; i < 3; i++)
            server.PvsTick(players);

        Assert.That((long)directChecksField.GetValue(pvs)!, Is.GreaterThan(0));
        Assert.That((long)directMismatchesField.GetValue(pvs)!, Is.Zero);
        Assert.That((long)wireChecksField.GetValue(pvs)!, Is.GreaterThan(0));
        Assert.That((long)wireMismatchesField.GetValue(pvs)!, Is.Zero);

        await pair.CleanReturnAsync();
    }

    // Pirate: reusing a Blood task slot must never reuse a recipient's component list.
    [Test]
    public async Task NativeOwnerChangesAfterComponentRemoval()
    {
        var libPath = GetNativeLibPath();
        if (libPath == null)
            Assert.Ignore("Set PVS_CORE_LIB to run the native owner test.");

        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, DummyTicker = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var players = await SetupDummyPlayers(server, map, 2);
        var target = players[0].AttachedEntity!.Value;
        var net = server.EntMan.GetNetEntity(target);
        var id = server.EntMan.ComponentFactory.GetRegistration<StationAlertLevelCacheComponent>().NetID!.Value;
        var (pvs, type) = GetPvs(server);
        var hook = type.GetField("GameStateTestHook", Flags)!;
        var ticks = type.GetField("_nativeCutoverTicks", Flags)!;
        var before = (int)ticks.GetValue(pvs)!;
        var changes = new ConcurrentQueue<ICommonSession>();
        var lists = new ConcurrentQueue<(ICommonSession, bool)>();

        void Capture(ICommonSession viewer, GameState state)
        {
            if (state.EntityStates.Value is not { } states)
                return;
            foreach (var item in states)
            {
                if (item.NetEntity != net)
                    continue;
                if (item.ComponentChanges.Value?.Any(c => c.NetID == id) == true)
                    changes.Enqueue(viewer);
                if (item.NetComponents is { } ids)
                    lists.Enqueue((viewer, ids.Contains(id)));
            }
        }

        await server.WaitPost(() =>
        {
            server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNativeLib, libPath!);
            server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNative, 2);
            server.EntMan.EnsureComponent<StationAlertLevelCacheComponent>(target);
            server.EntMan.EnsureComponent<WarpPointComponent>(target);
        });
        hook.SetValue(pvs, (Action<ICommonSession, GameState>)Capture);
        try
        {
            server.PvsTick(players);
            server.PvsTick(players);
            Assert.That(changes, Is.EquivalentTo(new[] { players[0] }));
            changes.Clear();
            lists.Clear();

            // The private component is unchanged but its ID belongs only in the owner's rebuilt set.
            await server.WaitPost(() => server.EntMan.RemoveComponent<WarpPointComponent>(target));
            server.PvsTick([players[1], players[0]]);
            Assert.That(changes, Is.Empty);
            Assert.That(lists, Is.EquivalentTo(new[] { (players[0], true), (players[1], false) }));

            await server.WaitPost(() =>
            {
                var other = server.EntMan.SpawnAtPosition("MobHuman", map.GridCoords);
                server.PlayerMan.SetAttachedEntity(players[0], other);
                server.PlayerMan.SetAttachedEntity(players[1], target);
            });
            server.PvsTick(players);
            Assert.That(changes, Is.EquivalentTo(new[] { players[1] }));
            Assert.That((int)ticks.GetValue(pvs)!, Is.EqualTo(before + 4));
        }
        finally
        {
            hook.SetValue(pvs, null);
        }
        await pair.CleanReturnAsync();
    }

    [TestCase(1, 0)]
    [TestCase(16, 4096)]
    public async Task NativeLeaveAfterUnchangedVisibility(int playerCount, int forced)
    {
        var libPath = GetNativeLibPath();
        if (libPath == null)
            Assert.Ignore("Set PVS_CORE_LIB to run the native leave test.");

        // Pirate: clear forced entities before the next test reuses this server.
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, DummyTicker = true, Dirty = forced > 0 });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var players = await SetupDummyPlayers(server, map, playerCount);
        var (pvs, type) = GetPvs(server);
        var ticks = type.GetField("_nativeCutoverTicks", Flags)!;
        var before = (int)ticks.GetValue(pvs)!;
        var far = map.GridCoords.Offset(new Vector2(250f, 0f));
        EntityUid leaving = default;
        EntityUid entering = default;
        await server.WaitPost(() =>
        {
            server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNativeLib, libPath!);
            server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNative, 2);
            leaving = server.EntMan.SpawnAttachedTo("Crowbar", map.GridCoords);
            entering = server.EntMan.SpawnAttachedTo("Crowbar", far);

            // Pirate: exercise a large shared view even when no entity states need building.
            var overrides = server.System<PvsOverrideSystem>();
            for (var i = 0; i < forced; i++)
                overrides.AddForceSend(server.EntMan.SpawnAtPosition(null, far));
        });

        // Pirate: the initial view can span multiple ticks due to the new-entity budget.
        // Pirate: fill the history and reuse returned lists on the parallel path.
        var warmup = forced > 0 ? 20 : 0;
        for (var i = 0; i < warmup; i++)
            server.PvsTick(players);

        var unchanged = server.Timing.CurTick;
        server.PvsTick(players);
        var sessions = (IDictionary)type.GetField("PlayerData", Flags)!.GetValue(pvs)!;
        var session = sessions[players[0]]!;
        var meta = server.EntMan.GetComponent<MetaDataComponent>(leaving);
        var index = typeof(MetaDataComponent).GetField("PvsData", Flags)!.GetValue(meta)!;
        var previous = GetSentIndices(session, unchanged);
        var sentTicks = 1;
        IList earlier;
        GameTick earlierTick;
        do
        {
            Assert.That(sentTicks, Is.LessThan(8), "The initial visibility list never stabilized.");
            earlier = previous;
            earlierTick = unchanged;
            unchanged = server.Timing.CurTick;
            server.PvsTick(players);
            sentTicks++;
            previous = GetSentIndices(session, unchanged);
        } while (!previous.Contains(index) || !earlier.Cast<object>().SequenceEqual(previous.Cast<object>()));

        foreach (var player in players)
        {
            var view = sessions[player]!;
            var sent = GetSentIndices(view, unchanged);
            Assert.That(sent.Count, Is.GreaterThanOrEqualTo(forced));
            Assert.That(sent, Is.Not.SameAs(GetSentIndices(view, earlierTick)));
            Assert.That(view.GetType().GetField("LastSent", Flags)!.GetValue(view), Is.Null);
        }

        // Pirate: same number of visible entities, but one of the indices has changed.
        await server.WaitPost(() =>
        {
            var transform = server.System<SharedTransformSystem>();
            transform.SetCoordinates(leaving, far);
            transform.SetCoordinates(entering, map.GridCoords);
        });
        var swapped = server.Timing.CurTick;
        server.PvsTick(players);
        Assert.That((int)ticks.GetValue(pvs)! - before, Is.EqualTo(warmup + sentTicks + 1));

        foreach (var player in players)
        {
            var view = sessions[player]!;
            var prior = GetSentIndices(view, unchanged);
            var current = GetSentIndices(view, swapped);
            Assert.That(current.Count, Is.EqualTo(prior.Count));
            Assert.That(prior.Contains(index), Is.True);
            Assert.That(current.Contains(index), Is.False);
            var data = GetVisibilityData(view, index);
            Assert.That(data.GetType().GetField("LastSeen", Flags)!.GetValue(data), Is.EqualTo(unchanged));
            Assert.That(data.GetType().GetField("EntityLastAcked", Flags)!.GetValue(data), Is.EqualTo(unchanged));
            Assert.That(data.GetType().GetField("LastLeftView", Flags)!.GetValue(data), Is.EqualTo(swapped));
            AssertSessionCleaned(view);
        }

        // Pirate: a deleted entity must not be retained until a future slot reuse.
        var slot = (int)index.GetType().GetProperty("Index")!.GetValue(index)!;
        var cached = (Entity<MetaDataComponent>[])type.GetField("_nativeIndexEntities", Flags)!.GetValue(pvs)!;
        Assert.That(cached[slot].Owner, Is.EqualTo(leaving));
        Assert.That(cached[slot].Comp, Is.SameAs(meta));
        await server.WaitPost(() => server.EntMan.DeleteEntity(leaving));
        Assert.That(cached[slot].Comp, Is.Null);
        await pair.CleanReturnAsync();
    }

    [TestCase(0)]
    [TestCase(2)]
    public async Task GridChunkReenteringViewUsesCurrentTransform(int mode)
    {
        var libPath = GetNativeLibPath();
        if (mode == 2 && libPath == null)
            Assert.Ignore("Set PVS_CORE_LIB to run the native moving grid test.");

        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, DummyTicker = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var players = await SetupDummyPlayers(server, map, 1);
        var viewer = players[0].AttachedEntity!.Value;
        var (pvs, type) = GetPvs(server);
        var hook = type.GetField("GameStateTestHook", Flags)!;
        var ticks = type.GetField("_nativeCutoverTicks", Flags)!;
        var before = (int)ticks.GetValue(pvs)!;
        var offset = new Vector2(96f, 0f);
        NetEntity target = default;
        var sent = new HashSet<NetEntity>();
        await server.WaitPost(() =>
        {
            if (mode == 2)
                server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNativeLib, libPath!);
            server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNative, mode);
            var maps = server.System<SharedMapSystem>();
            for (var x = 1; x <= 96; x++)
                maps.SetTile(map.Grid, new Robust.Shared.Maths.Vector2i(x, 0), map.Tile.Tile);

            var item = server.EntMan.SpawnAttachedTo("Crowbar", map.GridCoords.Offset(offset));
            target = server.EntMan.GetNetEntity(item);
            server.System<SharedEyeSystem>().SetOffset(viewer, offset);
        });

        void Capture(ICommonSession _, GameState state)
        {
            sent.Clear();
            foreach (var entity in state.EntityStates.Value!)
                sent.Add(entity.NetEntity);
        }

        hook.SetValue(pvs, (Action<ICommonSession, GameState>)Capture);
        try
        {
            server.PvsTick(players);
            Assert.That(sent, Does.Contain(target));
            await server.WaitPost(() => server.System<SharedEyeSystem>().SetOffset(viewer, Vector2.Zero));
            server.PvsTick(players);
            Assert.That(sent, Does.Not.Contain(target));

            // Only the near chunk is visible when the grid moves. The far chunk stays clean.
            await server.WaitPost(() => server.System<SharedTransformSystem>()
                .SetWorldPosition(map.Grid.Owner, new Vector2(128f, 0f)));
            server.PvsTick(players);
            Assert.That(sent, Does.Not.Contain(target));
            await server.WaitPost(() => server.System<SharedEyeSystem>().SetOffset(viewer, offset));
            server.PvsTick(players);
            Assert.That(sent, Does.Contain(target), "The far chunk still uses the grid's previous position.");
            if (mode == 2)
                Assert.That((int)ticks.GetValue(pvs)! - before, Is.EqualTo(4));
        }
        finally
        {
            hook.SetValue(pvs, null);
        }

        await pair.CleanReturnAsync();
    }

    [TestCase(2)]
    [TestCase(4)]
    public async Task TestDirectPackKeepsPerSessionOverrideScopes(int count)
    {
        var libPath = GetNativeLibPath();
        if (libPath == null)
            Assert.Ignore("Set PVS_CORE_LIB to run the direct override packing test.");

        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, DummyTicker = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var players = await SetupDummyPlayers(server, map, count);
        var (pvs, pvsType) = GetPvs(server);
        var hook = pvsType.GetField("GameStateTestHook", Flags)!;
        var ticks = pvsType.GetField("_nativeCutoverTicks", Flags)!;
        var before = (int)ticks.GetValue(pvs)!;
        var sent = new ConcurrentDictionary<ICommonSession, HashSet<NetEntity>>();
        var forced = new HashSet<NetEntity>();
        NetEntity parentNet = default;
        NetEntity childNet = default;

        void Capture(ICommonSession player, GameState state)
        {
            var ids = new HashSet<NetEntity>();
            foreach (var entity in state.EntityStates.Value!)
                ids.Add(entity.NetEntity);
            sent[player] = ids;
        }

        await server.WaitPost(() =>
        {
            server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNative, 2);
            server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNativeLib, libPath!);
            var far = map.GridCoords.Offset(new Vector2(250f, 0f));
            var parent = server.EntMan.SpawnAtPosition("Crowbar", far);
            var child = server.EntMan.SpawnAtPosition("Crowbar", far);
            server.System<SharedTransformSystem>().SetParent(child, parent);
            parentNet = server.EntMan.GetNetEntity(parent);
            childNet = server.EntMan.GetNetEntity(child);
            var overrides = server.System<PvsOverrideSystem>();
            overrides.AddForceSend(parent, players[0]);
            overrides.AddSessionOverride(parent, players[1]);

            // Pirate: force more than one 64-bit word of distinct indices for a single recipient.
            for (var i = 0; i < 65; i++)
            {
                var uid = server.EntMan.SpawnAtPosition(null, far);
                overrides.AddForceSend(uid, players[0]);
                forced.Add(server.EntMan.GetNetEntity(uid));
            }
        });

        hook.SetValue(pvs, (Action<ICommonSession, GameState>)Capture);
        try
        {
            server.PvsTick(players);
            Assert.That((int)ticks.GetValue(pvs)!, Is.EqualTo(before + 1));
            for (var i = 0; i < count; i++)
            {
                Assert.That(sent[players[i]].Contains(parentNet), Is.EqualTo(i < 2));
                Assert.That(sent[players[i]].Contains(childNet), Is.EqualTo(i == 1));
                Assert.That(sent[players[i]].Count(forced.Contains), Is.EqualTo(i == 0 ? 65 : 0));
            }

            // Pirate: the same indices must be legal again on the next tick.
            server.PvsTick(players);
            Assert.That((int)ticks.GetValue(pvs)!, Is.EqualTo(before + 2));
        }
        finally
        {
            hook.SetValue(pvs, null);
        }

        await pair.CleanReturnAsync();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task TestNativeWireAssemblyMatchesSerializeDirectByteForByte(bool asyncSend)
    {
        var libPath = GetNativeLibPath();
        if (libPath == null)
            Assert.Ignore("Set PVS_CORE_LIB to libpvs_core to run the native wire assembly test.");

        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, DummyTicker = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var players = await SetupDummyPlayers(server, map, 4);
        var player0Actor = players[0].AttachedEntity!.Value;
        var serializer = server.ResolveDependency<IRobustSerializer>();

        await server.WaitPost(() =>
        {
            server.CfgMan.SetCVar(CVars.NetPvsAsync, asyncSend);
            server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNative, 2);
            server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNativeLib, libPath!);
            server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNativeWire, true);
        });

        var (pvs, pvsType) = GetPvs(server);
        var forceSerializeField = pvsType.GetField("ForceSerializeForBenchmarks", Flags)!;
        var gsHookField = pvsType.GetField("GameStateTestHook", Flags)!;
        var wireHookField = pvsType.GetField("WireBytesTestHook", Flags)!;
        var assembledField = pvsType.GetField("_nativeWireAssembledSessions", Flags)!;
        var wireFallbacksField = pvsType.GetField("_nativeWireFallbacks", Flags)!;

        var parallel = server.ResolveDependency<IParallelManager>();
        var workerCount = parallel.GetType().GetProperty(nameof(IParallelManager.ParallelProcessCount))!;
        var previousCount = parallel.ParallelProcessCount;
        var options = (ParallelOptions)pvsType.GetField("_nativeParallelOptions", Flags)!.GetValue(pvs)!;

        var expectedBytes = new ConcurrentDictionary<ICommonSession, byte[]>();
        var actualBytes = new ConcurrentDictionary<ICommonSession, byte[]>();

        // Pirate: only this session knows about the distant entity, even after the slots are reversed.
        var recipient = players[0];
        NetEntity victimNet = default;
        var deletionRecipients = new ConcurrentQueue<ICommonSession>();

        void OnGameState(ICommonSession session, GameState state)
        {
            if (state.EntityDeletions.Value!.Contains(victimNet))
                deletionRecipients.Enqueue(session);

            using var ms = new MemoryStream();
            serializer.SerializeDirect(ms, state);
            expectedBytes[session] = ms.ToArray();
        }

        void OnWireBytes(ICommonSession session, ReadOnlyMemory<byte> bytes)
        {
            actualBytes[session] = bytes.ToArray();
        }

        forceSerializeField.SetValue(pvs, true);
        gsHookField.SetValue(pvs, (Action<ICommonSession, GameState>)OnGameState);
        wireHookField.SetValue(pvs, (Action<ICommonSession, ReadOnlyMemory<byte>>)OnWireBytes);

        var assembledBefore = (int)assembledField.GetValue(pvs)!;
        var fallbacksBefore = (int)wireFallbacksField.GetValue(pvs)!;

        try
        {
            EntityUid uiTarget = default;
            EntityUid victim = default;
            await server.WaitPost(() =>
            {
                uiTarget = server.EntMan.SpawnAtPosition("Crowbar", map.GridCoords);
                SetupUiTarget(server, uiTarget, player0Actor);
                victim = server.EntMan.SpawnAtPosition("Crowbar", map.GridCoords.Offset(new Vector2(250f, 0f)));
                victimNet = server.EntMan.GetNetEntity(victim);
                server.System<PvsOverrideSystem>().AddForceSend(victim, recipient);
            });

            // Pirate: exercise automatic-sized worker counts without changing the process thread pool.
            if (asyncSend)
                workerCount.SetValue(parallel, Environment.ProcessorCount + 1000);

            // Tick 1: initial full/new entities, non-empty PlayerStates, recipient-specific UI entity.
            expectedBytes.Clear();
            actualBytes.Clear();
            server.PvsTick(players);
            AssertWireMatches(players, expectedBytes, actualBytes, serializer, "tick 1");
            Assert.That(deletionRecipients, Is.Empty);
            Assert.That(options.MaxDegreeOfParallelism, Is.EqualTo(Math.Min(parallel.ParallelProcessCount, Environment.ProcessorCount)));

            // Pirate: force one native -2 retry. Other slots keep their larger previous payloads.
            var packs = (Array)pvsType.GetField("_nativeSessionPacks", Flags)!.GetValue(pvs)!;
            var slot = packs.GetValue(0)!;
            var buffer = slot.GetType().GetField("WireOutBuf", Flags)!;
            buffer.SetValue(slot, new byte[1]);

            // Delete an entity and dirty UI actors for tick 2 (exercises EntityDeletions + UI deltas).
            await server.WaitPost(() =>
            {
                server.EntMan.DeleteEntity(victim);
                var ui = server.EntMan.GetComponent<UserInterfaceComponent>(uiTarget);
                server.EntMan.DirtyField(uiTarget, ui, nameof(UserInterfaceComponent.Actors));
            });

            expectedBytes.Clear();
            actualBytes.Clear();
            // Reuse the slots for different recipients. No bytes from the prior UI state may leak.
            Array.Reverse(players);
            server.PvsTick(players);
            AssertWireMatches(players, expectedBytes, actualBytes, serializer, "tick 2");
            Assert.That(deletionRecipients, Is.EqualTo(new[] { recipient }));
            Assert.That(((byte[])buffer.GetValue(slot)!).Length, Is.GreaterThan(1));

            Assert.That((int)assembledField.GetValue(pvs)! - assembledBefore, Is.EqualTo(players.Length * 2));
            Assert.That((int)wireFallbacksField.GetValue(pvs)! - fallbacksBefore, Is.Zero);
        }
        finally
        {
            workerCount.SetValue(parallel, previousCount);
            pvsType.GetMethod("WaitSendTask", Flags)!.Invoke(pvs, null);
            forceSerializeField.SetValue(pvs, false);
            gsHookField.SetValue(pvs, null);
            wireHookField.SetValue(pvs, null);
        }

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TestNativeWireAssemblyFallsBackOnNativeError()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, DummyTicker = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var players = await SetupDummyPlayers(server, map, 4);
        var serializer = server.ResolveDependency<IRobustSerializer>();

        var (pvs, pvsType) = GetPvs(server);
        var forceSerializeField = pvsType.GetField("ForceSerializeForBenchmarks", Flags)!;
        var gsHookField = pvsType.GetField("GameStateTestHook", Flags)!;
        var wireHookField = pvsType.GetField("WireBytesTestHook", Flags)!;
        var wireFallbacksField = pvsType.GetField("_nativeWireFallbacks", Flags)!;
        var pvsLog = (ISawmill)pvsType.GetProperty("Log", Flags)!.GetValue(pvs)!;

        var expectedBytes = new ConcurrentDictionary<ICommonSession, byte[]>();
        var actualBytes = new ConcurrentDictionary<ICommonSession, byte[]>();

        void OnGameState(ICommonSession session, GameState state)
        {
            using var ms = new MemoryStream();
            serializer.SerializeDirect(ms, state);
            expectedBytes[session] = ms.ToArray();
        }

        void OnWireBytes(ICommonSession session, ReadOnlyMemory<byte> bytes)
        {
            actualBytes[session] = bytes.ToArray();
        }

        InstallPlanDirectStub(pvs, pvsType, 0);
        InstallAssembleDirectStub(pvs, pvsType, StubAssembleFailure);
        var oldLogLevel = pvsLog.Level;
        try
        {
            await server.WaitPost(() =>
            {
                server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNative, 2);
                server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNativeWire, true);
            });

            forceSerializeField.SetValue(pvs, true);
            gsHookField.SetValue(pvs, (Action<ICommonSession, GameState>)OnGameState);
            wireHookField.SetValue(pvs, (Action<ICommonSession, ReadOnlyMemory<byte>>)OnWireBytes);
            var fallbacksBefore = (int)wireFallbacksField.GetValue(pvs)!;

            pvsLog.Level = LogLevel.Fatal;
            Assert.DoesNotThrow(() => server.PvsTick(players));
            pvsLog.Level = oldLogLevel;

            Assert.That((int)wireFallbacksField.GetValue(pvs)! - fallbacksBefore, Is.EqualTo(players.Length));
            AssertWireMatches(players, expectedBytes, actualBytes, serializer, "fallback");
        }
        finally
        {
            pvsLog.Level = oldLogLevel;
            forceSerializeField.SetValue(pvs, false);
            gsHookField.SetValue(pvs, null);
            wireHookField.SetValue(pvs, null);
            Volatile.Write(ref _stubAssembleMode, 0);
            ResetNativeStub(pvs, pvsType);
        }

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TestShadowWireRespectsShadowSessionsCap()
    {
        var libPath = GetNativeLibPath();
        if (libPath == null)
            Assert.Ignore("Set PVS_CORE_LIB to libpvs_core to run the shadow session cap test.");

        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = false, DummyTicker = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var players = await SetupDummyPlayers(server, map, 6);

        await server.WaitPost(() =>
        {
            server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNative, 1);
            server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNativeLib, libPath!);
            server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNativeShadowSessions, 2);
        });

        var (pvs, pvsType) = GetPvs(server);
        var shadowChecksField = pvsType.GetField("_nativeShadowChecks", Flags)!;
        var shadowMismatchesField = pvsType.GetField("_nativeShadowMismatches", Flags)!;
        var directChecksField = pvsType.GetField("_nativeDirectShadowChecks", Flags)!;
        var directMismatchesField = pvsType.GetField("_nativeDirectShadowMismatches", Flags)!;
        var wireChecksField = pvsType.GetField("_nativeWireShadowChecks", Flags)!;
        var wireMismatchesField = pvsType.GetField("_nativeWireShadowMismatches", Flags)!;

        var shadowBefore = (long)shadowChecksField.GetValue(pvs)!;
        var directBefore = (long)directChecksField.GetValue(pvs)!;
        var wireBefore = (long)wireChecksField.GetValue(pvs)!;

        for (var i = 0; i < 3; i++)
            server.PvsTick(players);

        Assert.That((long)shadowChecksField.GetValue(pvs)! - shadowBefore, Is.EqualTo(6));
        Assert.That((long)directChecksField.GetValue(pvs)! - directBefore, Is.EqualTo(6));
        Assert.That((long)wireChecksField.GetValue(pvs)! - wireBefore, Is.EqualTo(6));
        Assert.That((long)shadowMismatchesField.GetValue(pvs)!, Is.Zero);
        Assert.That((long)directMismatchesField.GetValue(pvs)!, Is.Zero);
        Assert.That((long)wireMismatchesField.GetValue(pvs)!, Is.Zero);

        await pair.CleanReturnAsync();
    }

    private static void AssertWireMatches(
        ICommonSession[] players,
        ConcurrentDictionary<ICommonSession, byte[]> expectedBytes,
        ConcurrentDictionary<ICommonSession, byte[]> actualBytes,
        IRobustSerializer serializer,
        string label)
    {
        foreach (var player in players)
        {
            Assert.That(expectedBytes.TryGetValue(player, out var expected), Is.True, $"{label}: missing expected GameState for {player}");
            Assert.That(actualBytes.TryGetValue(player, out var actual), Is.True, $"{label}: missing wire bytes for {player}");
            Assert.That(actual, Is.EqualTo(expected), $"{label}: wire bytes mismatch for {player}");

            using var verifyStream = new MemoryStream(actual!);
            Assert.DoesNotThrow(() => serializer.DeserializeDirect<GameState>(verifyStream, out _),
                $"{label}: failed to deserialize wire bytes for {player}");
        }
    }

    private static async Task<ICommonSession[]> SetupDummyPlayers(
        RobustIntegrationTest.ServerIntegrationInstance server,
        TestMapData map,
        int count)
    {
        await server.WaitPost(() =>
        {
            server.CfgMan.SetCVar(CVars.NetPVS, true);
            server.CfgMan.SetCVar(CVars.ThreadParallelCount, 2);
            server.CfgMan.SetCVar(CVars.NetPvsAsync, false);
            server.CfgMan.SetCVar(PvsNativeCVars.NetPvsNative, 0);
        });

        var players = await server.AddDummySessions(count);
        var sessionInternal = typeof(ICommonSession).Assembly.GetType("Robust.Shared.Player.ICommonSessionInternal")!;
        var setStatus = sessionInternal.GetMethod("SetStatus")!;
        foreach (var player in players)
            setStatus.Invoke(player, new object[] { SessionStatus.InGame });

        await server.WaitPost(() =>
        {
            var mind = server.System<MindSystem>();
            for (var i = 0; i < count; i++)
            {
                var uid = server.EntMan.SpawnAtPosition("MobHuman", map.GridCoords);
                mind.ControlMob(players[i].UserId, uid);
            }
        });

        return players;
    }

    private static IList GetSentIndices(object session, GameTick tick)
    {
        var history = session.GetType().GetField("PreviouslySent", Flags)!.GetValue(session)!;
        return (IList)history.GetType().GetProperty("Item")!.GetValue(history, new object[] { tick })!;
    }

    private static object GetVisibilityData(object session, object index)
    {
        var memory = session.GetType().GetField("DataMemory", Flags)!.GetValue(session)!;
        var getRef = memory.GetType().GetMethod("GetRef", 0, new[] { typeof(int) })!;
        return getRef.Invoke(memory, new[] { index.GetType().GetProperty("Index")!.GetValue(index) })!;
    }

    private static void AssertSessionCleaned(object pvsSession)
    {
        Assert.That(pvsSession.GetType().GetField("ToSend", Flags)!.GetValue(pvsSession), Is.Null);
        Assert.That(pvsSession.GetType().GetField("NativeExpand", Flags)!.GetValue(pvsSession), Is.Null);
        Assert.That(pvsSession.GetType().GetField("StateStream", Flags)!.GetValue(pvsSession), Is.Null);
        var states = (ICollection)pvsSession.GetType().GetField("States", Flags)!.GetValue(pvsSession)!;
        var playerStates = (ICollection)pvsSession.GetType().GetField("PlayerStates", Flags)!.GetValue(pvsSession)!;
        Assert.That(states.Count, Is.Zero);
        Assert.That(playerStates.Count, Is.Zero);
        Assert.That((ICollection)pvsSession.GetType().GetField("Deletions", Flags)!.GetValue(pvsSession)!, Is.Empty);
    }

    private static void ResetNativeStub(object pvs, Type pvsType)
    {
        var reset = pvsType.GetMethod("ResetNativeForTests", Flags)!;
        reset.Invoke(pvs, null);
    }

    private static (object Pvs, Type Type) GetPvs(RobustIntegrationTest.ServerIntegrationInstance server)
    {
        var pvsType = typeof(PvsNativeCVars).Assembly.GetType("Robust.Server.GameStates.PvsSystem")!;
        var pvs = server.ResolveDependency<IEntitySystemManager>().GetEntitySystem(pvsType);
        return (pvs, pvsType);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate long PlanDirectDelegate(
        ulong metaPtr,
        uint metaLen,
        ulong dataPtrsPtr,
        ulong chunksPtr,
        uint chunkCount,
        ulong contentsPtr,
        uint contentsLen,
        IntPtr pack,
        nuint packLen,
        IntPtr outPtr,
        nuint outLen);

    private void InstallPlanDirectStub(object pvs, Type pvsType, int mode)
    {
        var availableField = pvsType.GetField("_nativeAvailable", Flags)!;
        availableField.SetValue(pvs, true);

        var setter = pvsType.GetMethod("SetNativePlanDirectForTests", Flags)!;
        _planDirectDelegate ??= StubPlanDirect;
        var fn = Marshal.GetFunctionPointerForDelegate(_planDirectDelegate);
        setter.Invoke(pvs, new object[] { fn });
        Volatile.Write(ref _stubMode, mode);
        Volatile.Write(ref _stubCalls, 0);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate long AssembleDirectDelegate(
        uint fromTick,
        uint toTick,
        uint lastInput,
        byte forceReliable,
        IntPtr deletionsPtr,
        nuint deletionsLen,
        ulong fragsPtr,
        uint fragsLen,
        ulong taskIdsPtr,
        uint taskIdCount,
        IntPtr playerStatesPtr,
        nuint playerStatesLen,
        IntPtr outPtr,
        nuint outLen);

    private void InstallAssembleDirectStub(object pvs, Type pvsType, int mode)
    {
        var setter = pvsType.GetMethod("SetNativeAssembleDirectForTests", Flags)!;
        _assembleDirectDelegate ??= StubAssembleDirect;
        var fn = Marshal.GetFunctionPointerForDelegate(_assembleDirectDelegate);
        setter.Invoke(pvs, new object[] { fn });
        Volatile.Write(ref _stubAssembleMode, mode);
    }

    private long StubAssembleDirect(
        uint fromTick,
        uint toTick,
        uint lastInput,
        byte forceReliable,
        IntPtr deletionsPtr,
        nuint deletionsLen,
        ulong fragsPtr,
        uint fragsLen,
        ulong taskIdsPtr,
        uint taskIdCount,
        IntPtr playerStatesPtr,
        nuint playerStatesLen,
        IntPtr outPtr,
        nuint outLen)
    {
        if (Volatile.Read(ref _stubAssembleMode) == StubAssembleFailure)
            return -1;
        return -1;
    }

    private long StubPlanDirect(
        ulong metaPtr,
        uint metaLen,
        ulong dataPtrsPtr,
        ulong chunksPtr,
        uint chunkCount,
        ulong contentsPtr,
        uint contentsLen,
        IntPtr pack,
        nuint packLen,
        IntPtr outPtr,
        nuint outLen)
    {
        var call = Interlocked.Increment(ref _stubCalls);
        var mode = Volatile.Read(ref _stubMode);
        if (mode == StubPartialFailure && call == 1)
            return -1;
        if (mode == StubRequireOver64KiB && outLen < 65548)
            return -2;
        if (mode >= StubTwoSessions)
        {
            if (outLen < 52)
                return -2;
            Marshal.WriteInt32(outPtr, 0, 2);
            for (var offset = 4; offset < 52; offset += 24)
            {
                Marshal.WriteInt32(outPtr, offset, 1); // one toSend index
                Marshal.WriteInt32(outPtr, offset + 4, _stubIndex);
                Marshal.WriteInt32(outPtr, offset + 8, 1); // one state
                Marshal.WriteInt32(outPtr, offset + 12, _stubIndex);
                Marshal.WriteInt32(outPtr, offset + 16, 2); // newly visible, from tick zero
                Marshal.WriteInt32(outPtr, offset + 20, 0);
            }

            // Only the second session changes. Keep each block structurally well-formed.
            if (mode == StubDuplicateIndex)
            {
                // Pirate: matching states for both entries leave the duplicate as the only error.
                int[] second = [2, _stubIndex, _stubIndex, 2, _stubIndex, 2, 0, _stubIndex, 2, 0];
                var end = 28 + second.Length * sizeof(int);
                if (outLen < (nuint)end)
                    return -2;

                Marshal.Copy(second, 0, outPtr + 28, second.Length);
                return end;
            }
            if (mode is StubFullMissingState or StubEnteringMissingState)
            {
                Marshal.WriteInt32(outPtr, 36, 0);
                return 40;
            }
            if (mode == StubEnteringWithDelta)
            {
                Marshal.WriteInt32(outPtr, 44, 3);
                Marshal.WriteInt32(outPtr, 48, _stubFromTick);
            }
            if (mode is StubUnexpectedFull or StubValidFull)
                Marshal.WriteInt32(outPtr, 44, 1);
            if (mode == StubInvalidIndex)
                Marshal.WriteInt32(outPtr, 32, (int)metaLen);
            if (mode == StubOverflowCount)
                Marshal.WriteInt32(outPtr, 28, 1 << 30);
            return mode == StubOversizedResult ? (1L << 32) + 52 : 52;
        }

        if (outLen < 12)
            return -2;

        Marshal.WriteInt32(outPtr, 0, 1); // session count
        Marshal.WriteInt32(outPtr, 4, 0); // toSend count
        Marshal.WriteInt32(outPtr, 8, 0); // state count
        return 12;
    }
}
