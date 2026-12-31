// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
using System.IO;
using System.Runtime.InteropServices;
using Content.Server._Pirate.Native;
using Content.Server.Power.Components;
using Content.Server.Power.Pow3r;
using Content.Shared.Power;
using Content.Shared.Power.Components;

namespace Content.Server.Power.EntitySystems;

public sealed partial class PowerNetSystem
{
    private const uint ExpectedPowerCoreAbi = 1;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint PowerCoreAbiVersionDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int PowerCoreTickDelegate(ref RawPowerTickArgs args);

    private readonly object _nativeInitLock = new();
    private bool _nativeInitAttempted;
    private bool _nativeAvailable;
    private BloodRuntime.ReadTrap? _readTrap;
    private PowerCoreTickDelegate? _nativeTick;
    private bool _nativeFailureLogged;

    private int _nativeMode;
    private long _nativeCutoverTicks;
    private long _csharpSoATicks;
    private long _nativeShadowChecks;
    private long _nativeShadowMismatches;
    private float _nativeShadowMaxDiff;
    private long _nativeFallbacks;

    internal long NativeCutoverTicks => _nativeCutoverTicks;
    internal long NativeFallbacks => _nativeFallbacks;

    // Owner lookup arrays indexed by PowerState slot index.
    private EntityUid[] _loadOwnerUid = new EntityUid[16];
    private ApcPowerReceiverComponent?[] _loadApcComp = new ApcPowerReceiverComponent?[16];
    private PowerConsumerComponent?[] _loadConsumerComp = new PowerConsumerComponent?[16];
    private uint[] _loadCheckStamp = new uint[16];

    private EntityUid[] _batOwnerUid = new EntityUid[16];
    private PowerNetworkBatteryComponent?[] _batComp = new PowerNetworkBatteryComponent?[16];
    private uint[] _batCheckStamp = new uint[16];

    private uint _dirtyTickStamp;

    private readonly record struct InternalBatEntry(
        EntityUid Uid,
        ApcPowerReceiverBatteryComponent ApcBat,
        ApcPowerReceiverComponent ApcRec,
        BatteryComponent Bat,
        MetaDataComponent Meta);

    private readonly List<InternalBatEntry> _internalBatReceivers = new(32);
    private bool _internalBatDirty = true;
    private int _lastBatTopologyVersion = -1;

    internal void SetNativeTickForTests(PowerCoreTickDelegate? tick, BloodRuntime.ReadTrap? readTrap = null)
    {
        _readTrap = readTrap;
        _nativeTick = tick;
        _nativeAvailable = tick != null;
        _nativeInitAttempted = true;
        _nativeFailureLogged = false;
    }

    internal void ResetNativeForTests()
    {
        lock (_nativeInitLock)
        {
            ClearNativeBinding();
            _nativeFailureLogged = false;
            _nativeCutoverTicks = 0;
            _csharpSoATicks = 0;
            _nativeShadowChecks = 0;
            _nativeShadowMismatches = 0;
            _nativeShadowMaxDiff = 0f;
            _nativeFallbacks = 0;
        }
    }

    private void OnPowerNativeModeChanged(int mode)
    {
        var prev = _nativeMode;
        _nativeMode = mode;
        ResetNativeInit();

        if ((mode == 2 || mode == 3) && prev != mode)
            _powerState.SoA.MarkAllAliveDirty();
        else if (mode is not (2 or 3))
        {
            _internalBatReceivers.Clear();
            _internalBatDirty = true;
        }
    }

    private void OnPowerNativeLibChanged(string _)
    {
        lock (_nativeInitLock)
        {
            ClearNativeBinding();
            _nativeFailureLogged = false;
        }
    }

    // BloodRuntime owns module lifetime. Drop only this system's delegates and retry
    // against the new path on demand, preserving diagnostic counters.
    private void ClearNativeBinding()
    {
        _nativeAvailable = false;
        _readTrap = null;
        _nativeInitAttempted = false;
        _nativeTick = null;
    }

    private void ResetNativeInit()
    {
        lock (_nativeInitLock)
        {
            if (!_nativeAvailable)
                _nativeInitAttempted = false;
            _nativeFailureLogged = false;
        }
    }

    private void EnsureLoadOwnerCapacity(int needed)
    {
        if (needed <= _loadOwnerUid.Length)
            return;

        var cap = Math.Max(_loadOwnerUid.Length, 16);
        while (cap < needed)
            cap *= 2;
        Array.Resize(ref _loadOwnerUid, cap);
        Array.Resize(ref _loadApcComp, cap);
        Array.Resize(ref _loadConsumerComp, cap);
        Array.Resize(ref _loadCheckStamp, cap);
    }

    private void EnsureBatteryOwnerCapacity(int needed)
    {
        if (needed <= _batOwnerUid.Length)
            return;

        var cap = Math.Max(_batOwnerUid.Length, 16);
        while (cap < needed)
            cap *= 2;
        Array.Resize(ref _batOwnerUid, cap);
        Array.Resize(ref _batComp, cap);
        Array.Resize(ref _batCheckStamp, cap);
    }

    private uint NextDirtyStamp()
    {
        _dirtyTickStamp++;
        if (_dirtyTickStamp == 0)
        {
            Array.Clear(_loadCheckStamp);
            Array.Clear(_batCheckStamp);
            _dirtyTickStamp = 1;
        }
        return _dirtyTickStamp;
    }

    private string ResolveNativeLibraryPath()
    {
        var configured = _cfg.GetCVar(PowerNativeCVars.PowerNativeLib);
        if (!string.IsNullOrWhiteSpace(configured))
            return configured;

        var env = Environment.GetEnvironmentVariable("POWER_CORE_LIB");
        if (!string.IsNullOrWhiteSpace(env))
            return env;

        var fileName = OperatingSystem.IsMacOS()
            ? "libpower_core.dylib"
            : OperatingSystem.IsWindows()
                ? "power_core.dll"
                : "libpower_core.so";

        var inNativeDir = Path.Combine(AppContext.BaseDirectory, "native", fileName);
        if (File.Exists(inNativeDir))
            return inNativeDir;

        var besideAssembly = Path.Combine(AppContext.BaseDirectory, fileName);
        if (File.Exists(besideAssembly))
            return besideAssembly;

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 6 && dir != null; i++)
        {
            var candidate = Path.Combine(dir.FullName, "Tools", "native", "power-core", fileName);
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        return string.Empty;
    }

    private bool EnsureNativeLoaded()
    {
        if (_nativeAvailable && _nativeTick != null)
            return true;

        lock (_nativeInitLock)
        {
            if (_nativeAvailable && _nativeTick != null)
                return true;
            if (_nativeInitAttempted)
                return false;

            _nativeInitAttempted = true;
            var path = ResolveNativeLibraryPath();
            if (string.IsNullOrWhiteSpace(path))
            {
                Log.Warning("power.native is enabled, but libpower_core could not be found (power.native_lib / POWER_CORE_LIB).");
                return false;
            }

            if (!NativeLibrary.TryLoad(path, out var handle))
            {
                Log.Error($"Failed to load native PowerNet library from '{path}'.");
                return false;
            }

            if (Marshal.SizeOf<RawPowerTickArgs>() != 208 || Marshal.SizeOf<RawActiveNet>() != 36 ||
                Marshal.SizeOf<RawSupply>() != 36 || Marshal.SizeOf<RawBattery>() != 64 ||
                Marshal.SizeOf<RawNetworkStats>() != 12 ||
                !BloodRuntime.TryBind(handle, "power_core", out var readTrap))
            {
                Log.Error($"Native power core '{path}' has incompatible ABI layout or no trap reader.");
                NativeLibrary.Free(handle);
                return false;
            }

            if (!NativeLibrary.TryGetExport(handle, "power_core_abi_version", out var versionPtr)
                || !NativeLibrary.TryGetExport(handle, "power_core_tick", out var tickPtr))
            {
                Log.Error($"Native PowerNet library '{path}' is missing required exports (power_core_abi_version / power_core_tick).");
                NativeLibrary.Free(handle);
                return false;
            }

            var abiFn = Marshal.GetDelegateForFunctionPointer<PowerCoreAbiVersionDelegate>(versionPtr);
            var abi = abiFn();
            if (readTrap() != 0 || abi != ExpectedPowerCoreAbi)
            {
                Log.Error($"Native PowerNet library '{path}' ABI version mismatch: got {abi}, expected {ExpectedPowerCoreAbi}.");
                NativeLibrary.Free(handle);
                return false;
            }

            BloodRuntime.Retain(handle);
            _readTrap = readTrap;
            _nativeTick = Marshal.GetDelegateForFunctionPointer<PowerCoreTickDelegate>(tickPtr);
            _nativeAvailable = true;
            Log.Info($"Loaded native PowerNet library '{path}' (ABI {abi}).");
            return true;
        }
    }

    private void PrepareSoAForTick()
    {
        var soa = _powerState.SoA;
        soa.RebuildAliveListsIfNeeded();
        _powerState.GroupedNets ??= _solver.GroupByNetworkDepth(_powerState);
        soa.RebuildTopologyIfNeeded(_powerState.GroupedNets);
    }

    private bool _scratchStats;
    private bool TryRunBloodSolver(float frameTime)
    {
        if (!EnsureNativeLoaded() || _nativeTick == null)
        {
            _nativeFallbacks++;
            return false;
        }

        PrepareSoAForTick();
        // Pirate: the solver writes through pinned pointers. A trap can occur after
        // battery charge or supply ramps have already advanced, so keep a rollback copy.
        var soa = _powerState.SoA;
        var snapshot = soa.GetOrCreateShadowBuffers();
        snapshot.CopyFrom(soa, !_scratchStats);
        soa.OutCounts[0] = soa.OutCounts[1] = uint.MaxValue;
        var args = soa.BuildTickArgs(frameTime);
        if (_scratchStats)
            args.NetStatsPtr = snapshot.NetStatsPtr;
        var rc = _nativeTick(ref args);
        if (_readTrap?.Invoke() is > 0 || (rc == 0 && !ValidChanges(soa)))
            rc = -1;

        if (rc != 0)
        {
            snapshot.RestoreAfterFailure(soa);
            _nativeFallbacks++;
            if (!_nativeFailureLogged)
            {
                _nativeFailureLogged = true;
                Log.Error($"power_core_tick returned {rc}; falling back to C# baseline for this tick.");
            }
            return false;
        }

        if (_scratchStats)
        {
            for (var i = 0; i < soa.ActiveNetsCount; i++)
            {
                var slot = soa.ActiveNets[i].NetSlot;
                soa.NetStats[slot] = snapshot.NetStats[slot];
            }
        }
        _nativeCutoverTicks++;
        _powerState.SoA.IndicesValidated = true;
        return true;
    }

    private static bool ValidChanges(PowerSoA soa)
    {
        var loads = soa.OutCounts[0];
        var batteries = soa.OutCounts[1];
        if (loads > soa.AliveLoadsCount || batteries > soa.AliveBatteriesCount)
            return false;

        // Pirate: pass 3 emits a sorted subset of each alive list. A stale or repeated
        // slot can displace a real power change even when both counts fit the buffers.
        for (var i = 0; i < loads; i++)
        {
            var slot = soa.OutChangedLoads[i];
            if (slot >= soa.LoadFlags.Length || (soa.LoadFlags[slot] & PowerSoAFlags.LoadAlive) == 0 ||
                (i > 0 && slot <= soa.OutChangedLoads[i - 1]) || !float.IsFinite(soa.LoadReceiving[slot]))
                return false;
        }

        for (var i = 0; i < batteries; i++)
        {
            var slot = soa.OutChangedBatSupply[i];
            if (slot >= soa.Batteries.Length || (soa.Batteries[slot].Flags & PowerSoAFlags.BatAlive) == 0 ||
                (i > 0 && slot <= soa.OutChangedBatSupply[i - 1]))
                return false;
        }

        // Storage is synced back to components even when supply has not changed.
        for (var i = 0; i < soa.AliveBatteriesCount; i++)
        {
            ref readonly var battery = ref soa.Batteries[soa.AliveBatteries[i]];
            if (!float.IsFinite(battery.CurrentStorage) || !float.IsFinite(battery.CurrentSupply))
                return false;
        }

        return true;
    }

    private void RunCSharpSoATick(float frameTime)
    {
        PrepareSoAForTick();
        PowerSoASolver.Tick(_powerState.SoA, frameTime);
        _csharpSoATicks++;
    }

    private void RunShadowTick(float frameTime)
    {
        if (!EnsureNativeLoaded() || _nativeTick == null)
        {
            _solver.Tick(frameTime, _powerState, _parMan);
            return;
        }

        PrepareSoAForTick();
        var soa = _powerState.SoA;
        var shadow = soa.GetOrCreateShadowBuffers();
        shadow.CopyFrom(_powerState.SoA);

        _solver.Tick(frameTime, _powerState, _parMan);

        var args = shadow.BuildTickArgs(soa, frameTime, forceValidate: true);
        var rc = _nativeTick(ref args);
        if (_readTrap?.Invoke() is > 0)
            rc = -1;
        if (rc != 0)
        {
            _nativeShadowMismatches++;
            Log.Error($"PowerNet shadow tick failed with native rc={rc}.");
            return;
        }

        VerifyShadowParity(soa, shadow);
        _nativeShadowChecks++;
    }

    private void VerifyShadowParity(PowerSoA soa, PowerSoA.ShadowBuffers shadow)
    {
        var mismatch = false;
        var maxDiff = _nativeShadowMaxDiff;
        string? detail = null;

        void CheckFloat(string kind, int slot, string field, float expected, float actual)
        {
            if (expected == actual || (float.IsNaN(expected) && float.IsNaN(actual)))
                return;
            var diff = MathF.Abs(expected - actual);
            if (diff > maxDiff)
                maxDiff = diff;
            var tol = MathF.Max(1e-4f, 1e-5f * MathF.Max(MathF.Abs(expected), MathF.Abs(actual)));
            if ((!float.IsFinite(diff) || diff > tol) && !mismatch)
            {
                mismatch = true;
                detail = $"{kind}[{slot}].{field}: expected={expected:G9}, actual={actual:G9}, diff={diff:G9}";
            }
        }

        for (var i = 0; i < soa.AliveLoadsCount; i++)
        {
            var slot = (int)soa.AliveLoads[i];
            CheckFloat("Load", slot, "ReceivingPower", soa.LoadReceiving[slot], shadow.LoadReceiving[slot]);
        }

        for (var i = 0; i < soa.AliveSuppliesCount; i++)
        {
            var slot = (int)soa.AliveSupplies[i];
            ref readonly var e = ref soa.Supplies[slot];
            ref readonly var a = ref shadow.Supplies[slot];
            CheckFloat("Supply", slot, "CurrentSupply", e.CurrentSupply, a.CurrentSupply);
            CheckFloat("Supply", slot, "RampTarget", e.RampTarget, a.RampTarget);
            CheckFloat("Supply", slot, "RampPosition", e.RampPosition, a.RampPosition);
            CheckFloat("Supply", slot, "AvailableSupply", e.AvailableSupply, a.AvailableSupply);
        }

        for (var i = 0; i < soa.AliveBatteriesCount; i++)
        {
            var slot = (int)soa.AliveBatteries[i];
            ref readonly var e = ref soa.Batteries[slot];
            ref readonly var a = ref shadow.Batteries[slot];
            CheckFloat("Battery", slot, "CurrentSupply", e.CurrentSupply, a.CurrentSupply);
            CheckFloat("Battery", slot, "CurrentStorage", e.CurrentStorage, a.CurrentStorage);
            CheckFloat("Battery", slot, "CurrentReceiving", e.CurrentReceiving, a.CurrentReceiving);
            CheckFloat("Battery", slot, "LoadingNetworkDemand", e.LoadingNetworkDemand, a.LoadingNetworkDemand);
            CheckFloat("Battery", slot, "AvailableSupply", e.AvailableSupply, a.AvailableSupply);
            CheckFloat("Battery", slot, "DesiredPower", e.DesiredPower, a.DesiredPower);
            CheckFloat("Battery", slot, "RampTarget", e.RampTarget, a.RampTarget);
            CheckFloat("Battery", slot, "RampPosition", e.RampPosition, a.RampPosition);
            CheckFloat("Battery", slot, "MaxEffectiveSupply", e.MaxEffectiveSupply, a.MaxEffectiveSupply);
            if (e.Flags != a.Flags && !mismatch)
            {
                mismatch = true;
                detail = $"Battery[{slot}].Flags: expected={e.Flags}, actual={a.Flags}";
            }
        }

        for (var i = 0; i < soa.ActiveNetsCount; i++)
        {
            var slot = (int)soa.ActiveNets[i].NetSlot;
            ref readonly var e = ref soa.NetStats[slot];
            ref readonly var a = ref shadow.NetStats[slot];
            CheckFloat("Net", slot, "LastCombinedLoad", e.LastCombinedLoad, a.LastCombinedLoad);
            CheckFloat("Net", slot, "LastCombinedSupply", e.LastCombinedSupply, a.LastCombinedSupply);
            CheckFloat("Net", slot, "LastCombinedMaxSupply", e.LastCombinedMaxSupply, a.LastCombinedMaxSupply);
        }

        _nativeShadowMaxDiff = maxDiff;
        if (mismatch)
        {
            _nativeShadowMismatches++;
            Log.Error($"PowerNet shadow mismatch #{_nativeShadowMismatches}: {detail}");
        }
    }

    private void EnsureInternalBatReceivers()
    {
        var batVersion = _battery.BatteryTopologyVersion;
        if (!_internalBatDirty && _lastBatTopologyVersion == batVersion)
            return;

        _internalBatReceivers.Clear();
        var batQuery = AllEntityQuery<ApcPowerReceiverBatteryComponent, ApcPowerReceiverComponent, BatteryComponent>();
        while (batQuery.MoveNext(out var uid, out var apcBattery, out var apcReceiver, out var battery))
        {
            _internalBatReceivers.Add(new InternalBatEntry(uid, apcBattery, apcReceiver, battery, MetaData(uid)));
        }
        _internalBatDirty = false;
        _lastBatTopologyVersion = batVersion;
    }

    private void UpdateApcPowerReceiverDirty(float frameTime)
    {
        _powerState.SoA.BeginDirtyPass();

        // Pass A: Internal battery receivers (typically ~16-22 entities on an entire station).
        EnsureInternalBatReceivers();
        var batEntries = CollectionsMarshal.AsSpan(_internalBatReceivers);
        for (var i = 0; i < batEntries.Length; i++)
        {
            ref readonly var entry = ref batEntries[i];
            var uid = entry.Uid;
            var metadata = entry.Meta;
            var apcBattery = entry.ApcBat;
            var apcReceiver = entry.ApcRec;
            var battery = entry.Bat;

            var powered = IsPoweredCalculate(apcReceiver);
            if (Paused(uid, metadata))
                continue;

            apcReceiver.Load = apcBattery.IdleLoad;
            var requireBattery = !powered && !apcReceiver.PowerDisabled;

            if (requireBattery)
            {
                _battery.ChangeCharge((uid, battery), -apcBattery.IdleLoad * frameTime);
            }
            else if (powered && !_battery.IsFull((uid, battery)))
            {
                apcReceiver.Load += apcBattery.BatteryRechargeRate * apcBattery.BatteryRechargeEfficiency;
                _battery.ChangeCharge((uid, battery), apcBattery.BatteryRechargeRate * frameTime);
            }

            var enableBattery = requireBattery && _battery.GetCharge((uid, battery)) > 0;

            if (apcBattery.Enabled != enableBattery)
            {
                apcBattery.Enabled = enableBattery;
                Dirty(uid, apcBattery, metadata);

                var apcBatteryEv = new ApcPowerReceiverBatteryChangedEvent(enableBattery);
                RaiseLocalEvent(uid, ref apcBatteryEv);

                _appearance.SetData(uid, PowerDeviceVisuals.BatteryPowered, enableBattery);
            }

            powered |= enableBattery;

            if (apcReceiver.Powered == powered)
                continue;

            apcReceiver.Powered = powered;
            Dirty(uid, apcReceiver, metadata);

            var ev = new PowerChangedEvent(powered, apcReceiver.NetworkLoad.ReceivingPower);
            RaiseLocalEvent(uid, ref ev);
        }

        // Pass B: Dirty non-battery receivers from solver output + C# setter dirty list.
        var soa = _powerState.SoA;
        var changedCount = (int)soa.OutCounts[0];
        var changed = soa.OutChangedLoads;
        var dirty = soa.ProcessingLoads;
        if (changedCount == 0 && dirty.Count == 0)
            return;

        var stamp = NextDirtyStamp();
        for (var i = 0; i < changedCount; i++)
            ProcessDirtyApcReceiver((int)changed[i], stamp);
        for (var i = 0; i < dirty.Count; i++)
            ProcessDirtyApcReceiver(dirty[i], stamp);
    }

    private void ProcessDirtyApcReceiver(int slot, uint stamp)
    {
        if ((uint)slot >= (uint)_loadOwnerUid.Length || _loadCheckStamp[slot] == stamp)
            return;
        _loadCheckStamp[slot] = stamp;

        var apcReceiver = _loadApcComp[slot];
        if (apcReceiver == null)
            return;

        var uid = _loadOwnerUid[slot];
        if (_apcBatteryQuery.HasComp(uid) && _batteryQuery.HasComp(uid))
            return;

        var powered = IsPoweredCalculate(apcReceiver);
        if (apcReceiver.Powered == powered)
            return;

        var metadata = MetaData(uid);
        if (Paused(uid, metadata))
            return;

        apcReceiver.Powered = powered;
        Dirty(uid, apcReceiver, metadata);

        var ev = new PowerChangedEvent(powered, apcReceiver.NetworkLoad.ReceivingPower);
        RaiseLocalEvent(uid, ref ev);
    }

    private void UpdatePowerConsumerDirty()
    {
        var soa = _powerState.SoA;
        var changedCount = (int)soa.OutCounts[0];
        var changed = soa.OutChangedLoads;
        var dirty = soa.ProcessingLoads;
        if (changedCount == 0 && dirty.Count == 0)
            return;

        var stamp = NextDirtyStamp();
        for (var i = 0; i < changedCount; i++)
            ProcessDirtyPowerConsumer((int)changed[i], stamp);
        for (var i = 0; i < dirty.Count; i++)
            ProcessDirtyPowerConsumer(dirty[i], stamp);
    }

    private void ProcessDirtyPowerConsumer(int slot, uint stamp)
    {
        if ((uint)slot >= (uint)_loadOwnerUid.Length || _loadCheckStamp[slot] == stamp)
            return;
        _loadCheckStamp[slot] = stamp;

        var consumer = _loadConsumerComp[slot];
        if (consumer == null)
            return;

        var uid = _loadOwnerUid[slot];
        if (Paused(uid))
            return;

        var newRecv = consumer.NetworkLoad.ReceivingPower;
        ref var lastRecv = ref consumer.LastReceived;
        if (MathHelper.CloseToPercent(lastRecv, newRecv))
            return;

        lastRecv = newRecv;
        var msg = new PowerConsumerReceivedChanged(newRecv, consumer.DrawRate);
        RaiseLocalEvent(uid, ref msg);
    }

    private void UpdateNetworkBatteryDirty()
    {
        var soa = _powerState.SoA;
        var changedCount = (int)soa.OutCounts[1];
        var changed = soa.OutChangedBatSupply;
        var dirty = soa.ProcessingBatSupply;
        if (changedCount == 0 && dirty.Count == 0)
            return;

        var stamp = NextDirtyStamp();
        for (var i = 0; i < changedCount; i++)
            ProcessDirtyNetworkBattery((int)changed[i], stamp);
        for (var i = 0; i < dirty.Count; i++)
            ProcessDirtyNetworkBattery(dirty[i], stamp);
    }

    private void ProcessDirtyNetworkBattery(int slot, uint stamp)
    {
        if ((uint)slot >= (uint)_batOwnerUid.Length || _batCheckStamp[slot] == stamp)
            return;
        _batCheckStamp[slot] = stamp;

        var powerNetBattery = _batComp[slot];
        if (powerNetBattery == null)
            return;

        var uid = _batOwnerUid[slot];
        if (Paused(uid))
            return;

        var lastSupply = powerNetBattery.LastSupply;
        var currentSupply = powerNetBattery.CurrentSupply;

        if (lastSupply == 0f && currentSupply != 0f)
        {
            var ev = new PowerNetBatterySupplyEvent(true);
            RaiseLocalEvent(uid, ref ev);
        }
        else if (lastSupply > 0f && currentSupply == 0f)
        {
            var ev = new PowerNetBatterySupplyEvent(false);
            RaiseLocalEvent(uid, ref ev);
        }

        powerNetBattery.LastSupply = currentSupply;
    }
}
