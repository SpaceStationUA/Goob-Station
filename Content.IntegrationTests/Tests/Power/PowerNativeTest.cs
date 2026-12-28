// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
using System.IO;
using System.Linq;
using System.Reflection;
using Content.Server.Power;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Power.Pow3r;
using Content.Shared.Coordinates;
using Content.Shared.Power;
using Content.Shared.Power.Components;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Log;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests.Power;

[TestFixture]
public sealed class PowerNativeTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: NativeGenDummy
  components:
  - type: NodeContainer
    nodes:
      output:
        !type:CableDeviceNode
        nodeGroupID: HVPower
  - type: PowerSupplier
    supplyRate: 1000
    supplyRampRate: 500
    supplyRampTolerance: 100
  - type: Transform
    anchored: true

- type: entity
  id: NativeConsumerDummy
  components:
  - type: Transform
    anchored: true
  - type: NodeContainer
    nodes:
      input:
        !type:CableDeviceNode
        nodeGroupID: HVPower
  - type: PowerConsumer
    drawRate: 250

- type: entity
  id: NativeSubstationDummy
  components:
  - type: NodeContainer
    nodes:
      input:
        !type:CableDeviceNode
        nodeGroupID: HVPower
      output:
        !type:CableDeviceNode
        nodeGroupID: MVPower
  - type: BatteryCharger
    voltage: High
  - type: BatteryDischarger
    voltage: Medium
  - type: PowerNetworkBattery
    maxChargeRate: 1000
    maxSupply: 1000
    supplyRampTolerance: 200
    supplyRampRate: 200
  - type: Battery
    netsync: false
    maxCharge: 10000
    startingCharge: 5000
  - type: Transform
    anchored: true

- type: entity
  id: NativeApcDummy
  components:
  - type: Battery
    netsync: false
    maxCharge: 10000
    startingCharge: 5000
  - type: PowerNetworkBattery
    maxChargeRate: 1000
    maxSupply: 1000
    supplyRampTolerance: 200
    supplyRampRate: 200
  - type: BatteryCharger
    voltage: Medium
  - type: BatteryDischarger
    voltage: Apc
  - type: Apc
    voltage: Apc
  - type: NodeContainer
    nodes:
      input:
        !type:CableDeviceNode
        nodeGroupID: MVPower
      output:
        !type:CableDeviceNode
        nodeGroupID: Apc
  - type: Transform
    anchored: true
  - type: UserInterface
    interfaces:
      enum.ApcUiKey.Key:
        type: ApcBoundUserInterface
  - type: AccessReader
    access: [['Engineering']]

- type: entity
  id: NativeApcReceiverDummy
  components:
  - type: ApcPowerReceiver
    powerLoad: 100
  - type: ExtensionCableReceiver
  - type: Transform
    anchored: true

- type: entity
  id: NativeApcBatteryReceiverDummy
  components:
  - type: ApcPowerReceiver
    powerLoad: 50
  - type: ApcPowerReceiverBattery
    idleLoad: 50
    batteryRechargeRate: 100
    batteryRechargeEfficiency: 1
  - type: Battery
    netsync: false
    maxCharge: 5000
    startingCharge: 1000
  - type: ExtensionCableReceiver
  - type: Transform
    anchored: true
";

    private static string RequirePowerCoreLib()
    {
        var env = Environment.GetEnvironmentVariable("POWER_CORE_LIB");
        if (!string.IsNullOrWhiteSpace(env))
        {
            Assert.That(File.Exists(env), Is.True, $"POWER_CORE_LIB does not exist: {env}");
            return env;
        }

        var fileName = OperatingSystem.IsWindows() ? "power_core.dll"
            : OperatingSystem.IsMacOS() ? "libpower_core.dylib" : "libpower_core.so";
        var packaged = Path.Combine(AppContext.BaseDirectory, "native", fileName);
        if (File.Exists(packaged))
            return packaged;
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir != null; i++)
        {
            var candidate = Path.Combine(dir.FullName, "Tools", "native", "power-core", fileName);
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        var message = $"Could not locate {fileName}. Build the power core or set POWER_CORE_LIB.";
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CI")))
            Assert.Ignore(message);
        Assert.Fail(message);
        return string.Empty;
    }

    private static T GetField<T>(object target, string name)
    {
        var field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (T)field.GetValue(target)!;
    }

    private static void InvokeMethod(object target, string name, params object?[] args)
    {
        var method = target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
        method.Invoke(target, args);
    }

    private sealed record ModeResult(
        bool RecPowered,
        bool BatRecPowered,
        bool AlwaysPowered,
        bool PausedPowered,
        float RecRecv,
        float ConsumerRecv,
        float SupplierSupply,
        float SupplierRamp,
        float SubStorage,
        float ApcStorage,
        int RecTransitions,
        int BatRecTransitions,
        int ConsumerTransitions,
        int SubSupplyTransitions,
        int ApcSupplyTransitions);

    private static async Task<ModeResult> RunMultiTierScenario(int mode, string libPath)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapSys = server.System<SharedMapSystem>();
        var metaSys = server.System<MetaDataSystem>();
        var powerNetSys = server.System<PowerNetSystem>();
        var batterySys = server.System<BatterySystem>();
        var recSys = server.System<PowerReceiverSystem>();
        var extSys = server.System<ExtensionCableSystem>();

        EntityUid gen = default, consumer = default, sub = default, apc = default;
        EntityUid rec = default, batRec = default, alwaysRec = default, pausedRec = default;

        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(PowerNativeCVars.PowerNativeLib, libPath);
            server.CfgMan.SetCVar(PowerNativeCVars.PowerNative, mode);

            mapSys.CreateMap(out var mapId);
            var grid = mapSys.CreateGridEntity(mapId);
            for (var x = 0; x < 5; x++)
                mapSys.SetTile(grid, new Vector2i(x, 0), new Tile(1));

            // Multi-tier chain: Gen -> HV -> Sub -> MV -> APC -> Apc receivers + HV consumer.
            entMan.SpawnAtPosition("CableHV", grid.Owner.ToCoordinates(0, 0));
            entMan.SpawnAtPosition("CableHV", grid.Owner.ToCoordinates(1, 0));
            entMan.SpawnAtPosition("CableMV", grid.Owner.ToCoordinates(1, 0));
            entMan.SpawnAtPosition("CableMV", grid.Owner.ToCoordinates(2, 0));
            var ext1 = entMan.SpawnAtPosition("CableApcExtension", grid.Owner.ToCoordinates(2, 0));
            var ext2 = entMan.SpawnAtPosition("CableApcExtension", grid.Owner.ToCoordinates(3, 0));
            extSys.SetProviderTransferRange(ext1, 4);
            extSys.SetProviderTransferRange(ext2, 4);

            gen = entMan.SpawnAtPosition("NativeGenDummy", grid.Owner.ToCoordinates(0, 0));
            consumer = entMan.SpawnAtPosition("NativeConsumerDummy", grid.Owner.ToCoordinates(0, 0));
            sub = entMan.SpawnAtPosition("NativeSubstationDummy", grid.Owner.ToCoordinates(1, 0));
            apc = entMan.SpawnAtPosition("NativeApcDummy", grid.Owner.ToCoordinates(2, 0));
            rec = entMan.SpawnAtPosition("NativeApcReceiverDummy", grid.Owner.ToCoordinates(3, 0));
            batRec = entMan.SpawnAtPosition("NativeApcBatteryReceiverDummy", grid.Owner.ToCoordinates(3, 0));
            alwaysRec = entMan.SpawnAtPosition("NativeApcReceiverDummy", grid.Owner.ToCoordinates(3, 0));
            pausedRec = entMan.SpawnAtPosition("NativeApcReceiverDummy", grid.Owner.ToCoordinates(3, 0));

            recSys.SetNeedsPower(alwaysRec, false);
            metaSys.SetEntityPaused(pausedRec, true);
        });

        // Let NodeGroupSystem build PowerNet/ApcNet and link ExtensionCable providers/receivers.
        await server.WaitRunTicks(1);

        ModeResult result = default!;
        await server.WaitAssertion(() =>
        {
            var supComp = entMan.GetComponent<PowerSupplierComponent>(gen);
            var recComp = entMan.GetComponent<ApcPowerReceiverComponent>(rec);
            var batRecComp = entMan.GetComponent<ApcPowerReceiverComponent>(batRec);
            var alwaysComp = entMan.GetComponent<ApcPowerReceiverComponent>(alwaysRec);
            var pausedComp = entMan.GetComponent<ApcPowerReceiverComponent>(pausedRec);
            var consComp = entMan.GetComponent<PowerConsumerComponent>(consumer);
            var subNetBat = entMan.GetComponent<PowerNetworkBatteryComponent>(sub);
            var apcNetBat = entMan.GetComponent<PowerNetworkBatteryComponent>(apc);
            var subBat = entMan.GetComponent<BatteryComponent>(sub);
            var apcBat = entMan.GetComponent<BatteryComponent>(apc);

            var cutBefore = GetField<long>(powerNetSys, "_nativeCutoverTicks");
            var soaBefore = GetField<long>(powerNetSys, "_csharpSoATicks");
            var fbBefore = GetField<long>(powerNetSys, "_nativeFallbacks");

            var recTrans = 0;
            var batRecTrans = 0;
            var consTrans = 0;
            var subSupTrans = 0;
            var apcSupTrans = 0;

            void StepTick()
            {
                var pRec = recComp.Powered;
                var pBatRec = batRecComp.Powered;
                var pCons = consComp.LastReceived;
                var pSub = subNetBat.LastSupply;
                var pApc = apcNetBat.LastSupply;

                powerNetSys.Update(0.05f);

                if (recComp.Powered != pRec) recTrans++;
                if (batRecComp.Powered != pBatRec) batRecTrans++;
                if (consComp.LastReceived != pCons && !(float.IsNaN(consComp.LastReceived) && float.IsNaN(pCons))) consTrans++;
                if ((pSub == 0f && subNetBat.LastSupply != 0f) || (pSub > 0f && subNetBat.LastSupply == 0f)) subSupTrans++;
                if ((pApc == 0f && apcNetBat.LastSupply != 0f) || (pApc > 0f && apcNetBat.LastSupply == 0f)) apcSupTrans++;
            }

            for (var i = 0; i < 20; i++)
                StepTick();

            // Toggle generator off to exercise battery discharge & ramp down.
            supComp.Enabled = false;
            for (var i = 0; i < 20; i++)
                StepTick();

            // Unpause paused receiver, restore generator, toggle receiver off and back on.
            metaSys.SetEntityPaused(pausedRec, false);
            supComp.Enabled = true;
            recSys.SetPowerDisabled(rec, true);
            for (var i = 0; i < 10; i++)
                StepTick();
            recSys.SetPowerDisabled(rec, false);
            for (var i = 0; i < 10; i++)
                StepTick();

            if (mode == 2)
            {
                Assert.That(GetField<long>(powerNetSys, "_nativeFallbacks") - fbBefore, Is.EqualTo(0));
                Assert.That(GetField<long>(powerNetSys, "_nativeCutoverTicks") - cutBefore, Is.EqualTo(60));
            }
            else if (mode == 3)
            {
                Assert.That(GetField<long>(powerNetSys, "_csharpSoATicks") - soaBefore, Is.EqualTo(60));
            }

            Assert.That(recTrans, Is.GreaterThanOrEqualTo(2), "Scenario should toggle receiver power");
            Assert.That(alwaysComp.Powered, Is.True);
            Assert.That(pausedComp.Powered, Is.True);

            result = new ModeResult(
                recComp.Powered,
                batRecComp.Powered,
                alwaysComp.Powered,
                pausedComp.Powered,
                recComp.PowerReceived,
                consComp.ReceivedPower,
                supComp.CurrentSupply,
                supComp.SupplyRampPosition,
                batterySys.GetCharge((sub, subBat)),
                batterySys.GetCharge((apc, apcBat)),
                recTrans,
                batRecTrans,
                consTrans,
                subSupTrans,
                apcSupTrans);

            server.CfgMan.SetCVar(PowerNativeCVars.PowerNative, 0);
        });

        await pair.CleanReturnAsync();
        return result;
    }

    [Test]
    public async Task TestShadowParityOnBoxWithChurn()
    {
        var libPath = RequirePowerCoreLib();
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var powerNetSys = server.System<PowerNetSystem>();

        await server.WaitAssertion(() =>
        {
            var opts = DeserializationOptions.Default with { InitializeMaps = true };
            Assert.That(entMan.System<MapLoaderSystem>().TryLoadMap(new ResPath("Maps/_Goobstation/box.yml"), out _, out _, opts), Is.True);
        });

        await server.WaitRunTicks(40);

        await server.WaitAssertion(() =>
        {
            InvokeMethod(powerNetSys, "ResetNativeForTests");
            server.CfgMan.SetCVar(PowerNativeCVars.PowerNativeLib, libPath);
            server.CfgMan.SetCVar(PowerNativeCVars.PowerNative, 1);

            var metaQuery = entMan.GetEntityQuery<MetaDataComponent>();
            var receivers = entMan.AllComponentsList<ApcPowerReceiverComponent>()
                .Where(x => x.Component.NeedsPower && (!metaQuery.TryGetComponent(x.Uid, out var m) || !m.EntityPaused))
                .OrderBy(x => x.Uid.Id)
                .Take(40)
                .Select(x => x.Component)
                .ToArray();
            var bats = entMan.AllComponentsList<PowerNetworkBatteryComponent>()
                .Where(x => x.Component.CanDischarge)
                .OrderBy(x => x.Uid.Id)
                .Take(6)
                .Select(x => x.Component)
                .ToArray();
            var sups = entMan.AllComponentsList<PowerSupplierComponent>()
                .OrderBy(x => x.Uid.Id)
                .Take(4)
                .Select(x => (x.Component, Orig: x.Component.MaxSupply))
                .ToArray();

            const float dt = 0.05f;
            for (var i = 0; i < 30; i++)
                powerNetSys.Update(dt);

            for (var i = 0; i < 30; i++)
            {
                for (var j = 0; j < Math.Min(10, receivers.Length); j++)
                {
                    var r = receivers[(i * 10 + j) % receivers.Length];
                    r.PowerDisabled = !r.PowerDisabled;
                }
                if (i % 10 == 0)
                {
                    for (var j = 0; j < Math.Min(2, bats.Length); j++)
                        bats[j].CanDischarge = !bats[j].CanDischarge;
                    var factor = (i / 10) % 2 == 0 ? 0.5f : 2.0f;
                    foreach (var (comp, orig) in sups)
                        comp.MaxSupply = orig * factor;
                }
                powerNetSys.Update(dt);
            }

            var checks = GetField<long>(powerNetSys, "_nativeShadowChecks");
            var mismatches = GetField<long>(powerNetSys, "_nativeShadowMismatches");
            Assert.Multiple(() =>
            {
                Assert.That(checks, Is.GreaterThanOrEqualTo(60));
                Assert.That(mismatches, Is.EqualTo(0));
            });

            server.CfgMan.SetCVar(PowerNativeCVars.PowerNative, 0);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TestCutoverAndCSharpSoAMatchBaseline()
    {
        var libPath = RequirePowerCoreLib();
        var baseline = await RunMultiTierScenario(0, libPath);
        var blood = await RunMultiTierScenario(2, libPath);
        var csharpSoa = await RunMultiTierScenario(3, libPath);

        Assert.Multiple(() =>
        {
            Assert.That(blood.RecPowered, Is.EqualTo(baseline.RecPowered));
            Assert.That(blood.BatRecPowered, Is.EqualTo(baseline.BatRecPowered));
            Assert.That(blood.AlwaysPowered, Is.EqualTo(baseline.AlwaysPowered));
            Assert.That(blood.PausedPowered, Is.EqualTo(baseline.PausedPowered));
            Assert.That(blood.RecRecv, Is.EqualTo(baseline.RecRecv).Within(1e-3f));
            Assert.That(blood.ConsumerRecv, Is.EqualTo(baseline.ConsumerRecv).Within(1e-3f));
            Assert.That(blood.SupplierSupply, Is.EqualTo(baseline.SupplierSupply).Within(1e-3f));
            Assert.That(blood.SupplierRamp, Is.EqualTo(baseline.SupplierRamp).Within(1e-3f));
            Assert.That(blood.SubStorage, Is.EqualTo(baseline.SubStorage).Within(1e-2f));
            Assert.That(blood.ApcStorage, Is.EqualTo(baseline.ApcStorage).Within(1e-2f));
            Assert.That(blood.RecTransitions, Is.EqualTo(baseline.RecTransitions));
            Assert.That(blood.BatRecTransitions, Is.EqualTo(baseline.BatRecTransitions));
            Assert.That(blood.ConsumerTransitions, Is.EqualTo(baseline.ConsumerTransitions));
            Assert.That(blood.SubSupplyTransitions, Is.EqualTo(baseline.SubSupplyTransitions));
            Assert.That(blood.ApcSupplyTransitions, Is.EqualTo(baseline.ApcSupplyTransitions));

            Assert.That(csharpSoa.RecPowered, Is.EqualTo(baseline.RecPowered));
            Assert.That(csharpSoa.BatRecPowered, Is.EqualTo(baseline.BatRecPowered));
            Assert.That(csharpSoa.AlwaysPowered, Is.EqualTo(baseline.AlwaysPowered));
            Assert.That(csharpSoa.PausedPowered, Is.EqualTo(baseline.PausedPowered));
            Assert.That(csharpSoa.RecRecv, Is.EqualTo(baseline.RecRecv).Within(1e-3f));
            Assert.That(csharpSoa.ConsumerRecv, Is.EqualTo(baseline.ConsumerRecv).Within(1e-3f));
            Assert.That(csharpSoa.SupplierSupply, Is.EqualTo(baseline.SupplierSupply).Within(1e-3f));
            Assert.That(csharpSoa.SupplierRamp, Is.EqualTo(baseline.SupplierRamp).Within(1e-3f));
            Assert.That(csharpSoa.SubStorage, Is.EqualTo(baseline.SubStorage).Within(1e-2f));
            Assert.That(csharpSoa.ApcStorage, Is.EqualTo(baseline.ApcStorage).Within(1e-2f));
            Assert.That(csharpSoa.RecTransitions, Is.EqualTo(baseline.RecTransitions));
            Assert.That(csharpSoa.BatRecTransitions, Is.EqualTo(baseline.BatRecTransitions));
            Assert.That(csharpSoa.ConsumerTransitions, Is.EqualTo(baseline.ConsumerTransitions));
            Assert.That(csharpSoa.SubSupplyTransitions, Is.EqualTo(baseline.SubSupplyTransitions));
            Assert.That(csharpSoa.ApcSupplyTransitions, Is.EqualTo(baseline.ApcSupplyTransitions));
        });
    }

    [Test]
    public async Task TestLoadChangedDuringApcDispatchIsRetriedWithUnchangedSupply()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapSys = server.System<SharedMapSystem>();
        var system = server.System<PowerNetSystem>();

        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(PowerNativeCVars.PowerNative, 3);
            mapSys.CreateMap(out var mapId);
            var grid = mapSys.CreateGridEntity(mapId);
            mapSys.SetTile(grid, new Vector2i(0, 0), new Tile(1));
            var uid = entMan.SpawnAtPosition("NativeApcReceiverDummy", grid.Owner.ToCoordinates(0, 0));
            var receiver = entMan.GetComponent<ApcPowerReceiverComponent>(uid);
            var load = receiver.NetworkLoad;
            load.DesiredPower = 1f;
            load.ReceivingPower = 1f;
            InvokeMethod(system, "UpdateApcPowerReceiverDirty", 0.05f);
            Assert.That(receiver.Powered, Is.True);

            // Same timing as a charger changing its load from a PowerChangedEvent callback.
            load.DesiredPower = 20f;
            InvokeMethod(system, "UpdatePowerConsumerDirty");
            InvokeMethod(system, "UpdateNetworkBatteryDirty");
            InvokeMethod(system, "UpdateApcPowerReceiverDirty", 0.05f);
            Assert.That(receiver.Powered, Is.False, "Receiving 1 W no longer covers the 20 W load.");
            server.CfgMan.SetCVar(PowerNativeCVars.PowerNative, 0);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(0)]
    [TestCase(2)]
    [TestCase(3)]
    public async Task RemovingInternalBatteryRechecksReceiverWithoutExternalSupply(int mode)
    {
        var lib = mode == 2 ? RequirePowerCoreLib() : null;
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapSys = server.System<SharedMapSystem>();
        var system = server.System<PowerNetSystem>();
        await server.WaitAssertion(() =>
        {
            if (lib != null)
            {
                system.ResetNativeForTests();
                server.CfgMan.SetCVar(PowerNativeCVars.PowerNativeLib, lib);
            }
            server.CfgMan.SetCVar(PowerNativeCVars.PowerNative, mode);
            mapSys.CreateMap(out var mapId);
            var grid = mapSys.CreateGridEntity(mapId);
            mapSys.SetTile(grid, new Vector2i(0, 0), new Tile(1));
            var uid = entMan.SpawnAtPosition("NativeApcBatteryReceiverDummy", grid.Owner.ToCoordinates(0, 0));
            var receiver = entMan.GetComponent<ApcPowerReceiverComponent>(uid);

            system.Update(0.05f);
            system.Update(0.05f);
            Assert.That(receiver.PowerReceived, Is.Zero);
            Assert.That(receiver.Powered, Is.True);
            entMan.RemoveComponent<BatteryComponent>(uid);
            system.Update(0.05f);
            Assert.That(receiver.Powered, Is.False);
            if (lib != null)
            {
                Assert.That(GetField<long>(system, "_nativeCutoverTicks"), Is.EqualTo(3));
                Assert.That(GetField<long>(system, "_nativeFallbacks"), Is.Zero);
            }
            server.CfgMan.SetCVar(PowerNativeCVars.PowerNative, 0);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public void TestWorkerSupplyWritesBypassDirtyQueueButCallbackWritesSurvive()
    {
        var state = new PowerState();
        var battery = new PowerState.Battery();
        battery.Bind(state.SoA, 0);
        state.SoA.BeginDirtyPass();
        battery.SetSolvedSupply(5f);
        state.SoA.BeginDirtyPass();
        Assert.That(state.SoA.ProcessingBatSupply, Is.Empty);
        battery.CurrentSupply = 10f;
        state.SoA.BeginDirtyPass();
        Assert.That(state.SoA.ProcessingBatSupply, Is.EqualTo(new[] { 0 }));
        battery.CurrentSupply = 0f;
        battery.CurrentSupply = 1f;
        state.SoA.BeginDirtyPass();
        Assert.That(state.SoA.ProcessingBatSupply, Is.EqualTo(new[] { 0 }));
    }

    [Test]
    public async Task TestLiveModeSwitching()
    {
        var libPath = RequirePowerCoreLib();
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapSys = server.System<SharedMapSystem>();
        var powerNetSys = server.System<PowerNetSystem>();
        var recSys = server.System<PowerReceiverSystem>();
        var extSys = server.System<ExtensionCableSystem>();

        EntityUid rec = default;
        await server.WaitAssertion(() =>
        {
            mapSys.CreateMap(out var mapId);
            var grid = mapSys.CreateGridEntity(mapId);
            mapSys.SetTile(grid, new Vector2i(0, 0), new Tile(1));
            mapSys.SetTile(grid, new Vector2i(1, 0), new Tile(1));

            entMan.SpawnAtPosition("CableHV", grid.Owner.ToCoordinates(0, 0));
            entMan.SpawnAtPosition("CableMV", grid.Owner.ToCoordinates(0, 0));
            var ext1 = entMan.SpawnAtPosition("CableApcExtension", grid.Owner.ToCoordinates(0, 0));
            entMan.SpawnAtPosition("CableApcExtension", grid.Owner.ToCoordinates(1, 0));
            extSys.SetProviderTransferRange(ext1, 4);
            entMan.SpawnAtPosition("NativeGenDummy", grid.Owner.ToCoordinates(0, 0));
            entMan.SpawnAtPosition("NativeSubstationDummy", grid.Owner.ToCoordinates(0, 0));
            entMan.SpawnAtPosition("NativeApcDummy", grid.Owner.ToCoordinates(0, 0));
            rec = entMan.SpawnAtPosition("NativeApcReceiverDummy", grid.Owner.ToCoordinates(1, 0));
        });

        await server.WaitRunTicks(1);

        await server.WaitAssertion(() =>
        {
            var recComp = entMan.GetComponent<ApcPowerReceiverComponent>(rec);
            server.CfgMan.SetCVar(PowerNativeCVars.PowerNativeLib, libPath);

            int[] modes = { 0, 1, 2, 3, 0 };
            foreach (var mode in modes)
            {
                server.CfgMan.SetCVar(PowerNativeCVars.PowerNative, mode);
                recSys.SetPowerDisabled(rec, false);
                for (var i = 0; i < 5; i++)
                    powerNetSys.Update(0.05f);
                Assert.That(recComp.Powered, Is.True, $"Expected powered in mode {mode}");

                recSys.SetPowerDisabled(rec, true);
                for (var i = 0; i < 5; i++)
                    powerNetSys.Update(0.05f);
                Assert.That(recComp.Powered, Is.False, $"Expected unpowered when disabled in mode {mode}");
            }
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TestMissingLibraryAndNativeErrorFallback()
    {
        var libPath = RequirePowerCoreLib();
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapSys = server.System<SharedMapSystem>();
        var powerNetSys = server.System<PowerNetSystem>();
        var extSys = server.System<ExtensionCableSystem>();

        EntityUid rec = default;
        await server.WaitAssertion(() =>
        {
            mapSys.CreateMap(out var mapId);
            var grid = mapSys.CreateGridEntity(mapId);
            mapSys.SetTile(grid, new Vector2i(0, 0), new Tile(1));
            entMan.SpawnAtPosition("CableHV", grid.Owner.ToCoordinates(0, 0));
            entMan.SpawnAtPosition("CableMV", grid.Owner.ToCoordinates(0, 0));
            var ext = entMan.SpawnAtPosition("CableApcExtension", grid.Owner.ToCoordinates(0, 0));
            extSys.SetProviderTransferRange(ext, 4);
            entMan.SpawnAtPosition("NativeGenDummy", grid.Owner.ToCoordinates(0, 0));
            entMan.SpawnAtPosition("NativeSubstationDummy", grid.Owner.ToCoordinates(0, 0));
            entMan.SpawnAtPosition("NativeApcDummy", grid.Owner.ToCoordinates(0, 0));
            rec = entMan.SpawnAtPosition("NativeApcReceiverDummy", grid.Owner.ToCoordinates(0, 0));
        });

        await server.WaitRunTicks(1);

        await server.WaitAssertion(() =>
        {
            var recComp = entMan.GetComponent<ApcPowerReceiverComponent>(rec);

            var powerLog = server.ResolveDependency<ILogManager>().GetSawmill("system.power_net");
            var oldLogLevel = powerLog.Level;
            try
            {
                powerLog.Level = LogLevel.Fatal;

                // 1. Missing library falls back cleanly to C# baseline.
                InvokeMethod(powerNetSys, "ResetNativeForTests");
                server.CfgMan.SetCVar(PowerNativeCVars.PowerNativeLib, "/nonexistent/libpower_core_missing.dylib");
                server.CfgMan.SetCVar(PowerNativeCVars.PowerNative, 2);
                powerNetSys.Update(0.05f);
                Assert.That(GetField<long>(powerNetSys, "_nativeFallbacks"), Is.GreaterThan(0));
                Assert.That(recComp.Powered, Is.True);

                // 2. Native error (-1) falls back same-tick cleanly.
                InvokeMethod(powerNetSys, "ResetNativeForTests");
                var failTick = (PowerNetSystem.PowerCoreTickDelegate)((ref RawPowerTickArgs _) => -1);
                powerNetSys.SetNativeTickForTests(failTick);
                powerNetSys.Update(0.05f);
                Assert.That(GetField<long>(powerNetSys, "_nativeFallbacks"), Is.EqualTo(1));
                Assert.That(recComp.Powered, Is.True);

                // Blood returns zero on a trap, even after writing to the pinned battery storage.
                // Inspect the rollback before the baseline solver gets a chance to touch it.
                powerNetSys.ResetNativeForTests();
                var soa = GetField<PowerState>(powerNetSys, "_powerState").SoA;
                Assert.That(soa.AliveBatteriesCount, Is.GreaterThan(0));
                var index = soa.AliveBatteries[0];
                var storage = soa.Batteries[index].CurrentStorage;
                powerNetSys.SetNativeTickForTests((ref RawPowerTickArgs _) =>
                {
                    soa.Batteries[index].CurrentStorage = storage + 100f;
                    soa.OutCounts[0] = soa.OutCounts[1] = 0;
                    return 0;
                }, () => 1);
                InvokeMethod(powerNetSys, "TryRunBloodSolver", 0.05f);
                Assert.That(soa.Batteries[index].CurrentStorage, Is.EqualTo(storage));
                Assert.That(GetField<long>(powerNetSys, "_nativeCutoverTicks"), Is.Zero);
                Assert.That(GetField<long>(powerNetSys, "_nativeFallbacks"), Is.EqualTo(1));

                // Storage changes independently from the supply dirty list.
                powerNetSys.SetNativeTickForTests((ref RawPowerTickArgs _) =>
                {
                    soa.Batteries[index].CurrentStorage = float.NaN;
                    soa.OutCounts[0] = soa.OutCounts[1] = 0;
                    return 0;
                });
                InvokeMethod(powerNetSys, "TryRunBloodSolver", 0.05f);
                Assert.That(soa.Batteries[index].CurrentStorage, Is.EqualTo(storage));
                Assert.That(GetField<long>(powerNetSys, "_nativeFallbacks"), Is.EqualTo(2));

                // A duplicate slot is in bounds but masks another battery's event.
                Assert.That(soa.AliveBatteriesCount, Is.GreaterThanOrEqualTo(2));
                powerNetSys.SetNativeTickForTests((ref RawPowerTickArgs _) =>
                {
                    soa.OutCounts[0] = 0;
                    soa.OutCounts[1] = 2;
                    soa.OutChangedBatSupply[0] = soa.OutChangedBatSupply[1] = index;
                    return 0;
                });
                InvokeMethod(powerNetSys, "TryRunBloodSolver", 0.05f);
                Assert.That(GetField<long>(powerNetSys, "_nativeCutoverTicks"), Is.Zero);
                Assert.That(GetField<long>(powerNetSys, "_nativeFallbacks"), Is.EqualTo(3));
            }
            finally
            {
                powerLog.Level = oldLogLevel;
            }

            // 3. Resetting to valid lib reloads and runs native cutover.
            InvokeMethod(powerNetSys, "ResetNativeForTests");
            server.CfgMan.SetCVar(PowerNativeCVars.PowerNativeLib, libPath);
            powerNetSys.Update(0.05f);
            Assert.That(GetField<long>(powerNetSys, "_nativeCutoverTicks"), Is.EqualTo(1));
            Assert.That(GetField<long>(powerNetSys, "_nativeFallbacks"), Is.EqualTo(0));
            Assert.That(recComp.Powered, Is.True);

            // Changing a successfully loaded path must invalidate the old delegates without a test reset.
            server.CfgMan.SetCVar(PowerNativeCVars.PowerNativeLib, libPath + ".missing");
            Assert.That(GetField<bool>(powerNetSys, "_nativeAvailable"), Is.False);
            server.CfgMan.SetCVar(PowerNativeCVars.PowerNativeLib, libPath);
            powerNetSys.Update(0.05f);
            Assert.That(GetField<long>(powerNetSys, "_nativeCutoverTicks"), Is.EqualTo(2));

            server.CfgMan.SetCVar(PowerNativeCVars.PowerNative, 0);
        });

        await pair.CleanReturnAsync();
    }
}
