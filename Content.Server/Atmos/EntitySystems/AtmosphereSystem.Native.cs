// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
using System.IO;
using BenchCounter = Robust.Shared.GameObjects.RunnerProbe;
using CpuClock = System.Diagnostics.Stopwatch;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Content.Server._Pirate.Native;
using Content.Server.Atmos.Components;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;

namespace Content.Server.Atmos.EntitySystems;

public sealed partial class AtmosphereSystem
{
    private const uint ExpectedAtmosCoreAbi = 1;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint AtmosCoreAbiVersionDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int AtmosCoreDeltaPressureDelegate(ref RawDeltaPressureArgs args);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int AtmosCoreLindaStepDelegate(ref RawLindaArgs args);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int AtmosCoreEqualizeZoneDelegate(ref RawMonstermosArgs args);

    private readonly object _nativeInitLock = new();
    private bool _nativeInitAttempted;
    private bool _nativeAvailable;
    private BloodRuntime.ReadTrap? _readTrap;
    private AtmosCoreDeltaPressureDelegate? _nativeDeltaPressure;
    private AtmosCoreLindaStepDelegate? _nativeLindaStep;
    private AtmosCoreEqualizeZoneDelegate? _nativeEqualizeZone;
    private bool _nativeFailureLogged;

    private int _nativeMode;
    private long _nativeLindaRuns;
    private long _nativeMonstermosRuns;
    private long _nativeDeltaPressureRuns;
    private long _csharpSoALindaRuns;
    private long _csharpSoAMonstermosRuns;
    private long _csharpSoADeltaPressureRuns;
    private long _nativeShadowChecks;
    private long _lindaShadowComparedTiles;
    private long _lindaShadowReactionSkips;
    private long _lindaZAtmosSkips;
    private long _nativeShadowMismatches;
    private float _nativeShadowMaxDiff;
    private long _nativeFallbacks;

    private readonly LindaSoABuffers _lindaBuffers = new();
    private readonly LindaSoABuffers _shadowLindaBuffers = new();
    private readonly MonstermosSoABuffers _monstermosBuffers = new();
    private readonly MonstermosSoABuffers _shadowMonstermosBuffers = new();
    private int _reactionCount;

    private int _tilePackStamp;
    private TileAtmosphere[] _lindaSlotTiles = new TileAtmosphere[256];
    private ExcitedGroup?[] _lindaSlotGroups = new ExcitedGroup?[64];
    private readonly Dictionary<ExcitedGroup, int> _lindaGroupMap = new(64);
    private readonly TileAtmosphere[] _monstermosZoneTiles = new TileAtmosphere[Atmospherics.MonstermosTileLimit];
    private readonly TileAtmosphere[] _shadowMonstermosZoneTiles = new TileAtmosphere[Atmospherics.MonstermosTileLimit];
    private GasMixture? _hotspotScratch;

    internal bool FastAtmos => _nativeMode == 3 || (_nativeMode == 2 && _nativeAvailable);
    internal int NativeMode => _nativeMode;
    internal bool NativeAvailable => _nativeAvailable;
    internal long NativeLindaRuns => _nativeLindaRuns;
    internal long NativeMonstermosRuns => _nativeMonstermosRuns;
    internal long NativeDeltaPressureRuns => _nativeDeltaPressureRuns;
    internal long CSharpSoALindaRuns => _csharpSoALindaRuns;
    internal long CSharpSoAMonstermosRuns => _csharpSoAMonstermosRuns;
    internal long CSharpSoADeltaPressureRuns => _csharpSoADeltaPressureRuns;
    internal long NativeShadowChecks => _nativeShadowChecks;
    internal long LindaShadowComparedTiles => _lindaShadowComparedTiles;
    internal long LindaShadowReactionSkips => _lindaShadowReactionSkips;
    internal long LindaZAtmosSkips => _lindaZAtmosSkips;
    internal long NativeShadowMismatches => _nativeShadowMismatches;
    internal float NativeShadowMaxDiff => _nativeShadowMaxDiff;
    internal long NativeFallbacks => _nativeFallbacks;

    internal void SetNativeForTests(
        AtmosCoreDeltaPressureDelegate? deltaPressure,
        AtmosCoreLindaStepDelegate? lindaStep,
        AtmosCoreEqualizeZoneDelegate? equalizeZone)
    {
        lock (_nativeInitLock)
        {
            _nativeDeltaPressure = deltaPressure;
            _nativeLindaStep = lindaStep;
            _nativeEqualizeZone = equalizeZone;
            _nativeAvailable = deltaPressure != null && lindaStep != null && equalizeZone != null;
            _nativeInitAttempted = true;
            _nativeFailureLogged = false;
        }
    }

    internal void ResetNativeForTests()
    {
        lock (_nativeInitLock)
        {
            ClearNativeBinding();
            _nativeFailureLogged = false;
            _nativeLindaRuns = 0;
            _nativeMonstermosRuns = 0;
            _nativeDeltaPressureRuns = 0;
            _csharpSoALindaRuns = 0;
            _csharpSoAMonstermosRuns = 0;
            _csharpSoADeltaPressureRuns = 0;
            _nativeShadowChecks = 0;
            _lindaShadowComparedTiles = 0;
            _lindaShadowReactionSkips = 0;
            _lindaZAtmosSkips = 0;
            _nativeShadowMismatches = 0;
            _nativeShadowMaxDiff = 0f;
            _nativeFallbacks = 0;
        }
    }

    private void OnAtmosNativeModeChanged(int mode)
    {
        _nativeMode = mode;
        ResetNativeInit();
    }

    private void OnAtmosNativeLibChanged(string _)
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
        _nativeDeltaPressure = null;
        _nativeLindaStep = null;
        _nativeEqualizeZone = null;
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

    private int NextTilePackStamp()
    {
        _tilePackStamp++;
        if (_tilePackStamp <= 0)
        {
            _tilePackStamp = 1;
            var query = EntityQueryEnumerator<GridAtmosphereComponent>();
            while (query.MoveNext(out var ga))
            {
                foreach (var tile in ga.Tiles.Values)
                    tile.NativeStamp = 0;
            }
        }
        return _tilePackStamp;
    }

    private void EnsureLindaTileObjCapacity(int needed)
    {
        if (needed <= _lindaSlotTiles.Length)
            return;
        var cap = AtmosSoAMem.NextCap(_lindaSlotTiles.Length, needed, 256);
        Array.Resize(ref _lindaSlotTiles, cap);
    }

    private void EnsureLindaGroupObjCapacity(int needed)
    {
        if (needed <= _lindaSlotGroups.Length)
            return;
        var cap = AtmosSoAMem.NextCap(_lindaSlotGroups.Length, needed, 64);
        Array.Resize(ref _lindaSlotGroups, cap);
    }

    private string ResolveNativeLibraryPath()
    {
        var configured = _cfg.GetCVar(AtmosNativeCVars.AtmosNativeLib);
        if (!string.IsNullOrWhiteSpace(configured))
            return configured;

        var env = Environment.GetEnvironmentVariable("ATMOS_CORE_LIB");
        if (!string.IsNullOrWhiteSpace(env))
            return env;

        var fileName = OperatingSystem.IsMacOS()
            ? "libatmos_core.dylib"
            : OperatingSystem.IsWindows()
                ? "atmos_core.dll"
                : "libatmos_core.so";

        var inNativeDir = Path.Combine(AppContext.BaseDirectory, "native", fileName);
        if (File.Exists(inNativeDir))
            return inNativeDir;

        var besideAssembly = Path.Combine(AppContext.BaseDirectory, fileName);
        if (File.Exists(besideAssembly))
            return besideAssembly;

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 6 && dir != null; i++)
        {
            var candidate = Path.Combine(dir.FullName, "Tools", "native", "atmos-core", fileName);
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        return string.Empty;
    }

    private bool EnsureNativeLoaded()
    {
        if (_nativeAvailable && _nativeDeltaPressure != null && _nativeLindaStep != null && _nativeEqualizeZone != null)
            return true;

        lock (_nativeInitLock)
        {
            if (_nativeAvailable && _nativeDeltaPressure != null && _nativeLindaStep != null && _nativeEqualizeZone != null)
                return true;
            if (_nativeInitAttempted)
                return false;

            _nativeInitAttempted = true;
            var path = ResolveNativeLibraryPath();
            if (string.IsNullOrWhiteSpace(path))
            {
                Log.Warning("atmos.native is enabled, but libatmos_core could not be found (atmos.native_lib / ATMOS_CORE_LIB).");
                return false;
            }

            if (!NativeLibrary.TryLoad(path, out var handle))
            {
                Log.Error($"Failed to load native Atmos library from '{path}'.");
                return false;
            }

            if (Marshal.SizeOf<RawLindaArgs>() != 216 || Marshal.SizeOf<RawMonstermosArgs>() != 168 ||
                Marshal.SizeOf<RawDeltaPressureArgs>() != 48 ||
                !BloodRuntime.TryBind(handle, "atmos_core", out var readTrap))
            {
                Log.Error($"Native atmos core '{path}' has incompatible ABI layout or no trap reader.");
                NativeLibrary.Free(handle);
                return false;
            }

            if (!NativeLibrary.TryGetExport(handle, "atmos_core_abi_version", out var versionPtr)
                || !NativeLibrary.TryGetExport(handle, "atmos_core_delta_pressure", out var dpPtr)
                || !NativeLibrary.TryGetExport(handle, "atmos_core_linda_step", out var lindaPtr)
                || !NativeLibrary.TryGetExport(handle, "atmos_core_equalize_zone", out var eqPtr))
            {
                Log.Error($"Native Atmos library '{path}' is missing required exports (atmos_core_abi_version / atmos_core_delta_pressure / atmos_core_linda_step / atmos_core_equalize_zone).");
                NativeLibrary.Free(handle);
                return false;
            }

            var abiFn = Marshal.GetDelegateForFunctionPointer<AtmosCoreAbiVersionDelegate>(versionPtr);
            var abi = abiFn();
            if (readTrap() != 0 || abi != ExpectedAtmosCoreAbi)
            {
                Log.Error($"Native Atmos library '{path}' ABI version mismatch: got {abi}, expected {ExpectedAtmosCoreAbi}.");
                NativeLibrary.Free(handle);
                return false;
            }

            BloodRuntime.Retain(handle);
            _readTrap = readTrap;
            _nativeDeltaPressure = Marshal.GetDelegateForFunctionPointer<AtmosCoreDeltaPressureDelegate>(dpPtr);
            _nativeLindaStep = Marshal.GetDelegateForFunctionPointer<AtmosCoreLindaStepDelegate>(lindaPtr);
            _nativeEqualizeZone = Marshal.GetDelegateForFunctionPointer<AtmosCoreEqualizeZoneDelegate>(eqPtr);
            _nativeAvailable = true;
            Log.Info($"Loaded native Atmos library '{path}' (ABI {abi}).");
            return true;
        }
    }

    private void RebuildReactionFilters()
    {
        var gasCount = Math.Min(AtmosSoAFlags.GasCount, GasSpecificHeats.Length);
        Array.Clear(_lindaBuffers.SpecificHeats);
        Array.Clear(_shadowLindaBuffers.SpecificHeats);
        Array.Clear(_monstermosBuffers.SpecificHeats);
        Array.Clear(_shadowMonstermosBuffers.SpecificHeats);

        for (var g = 0; g < gasCount; g++)
        {
            var sh = GasSpecificHeats[g];
            _lindaBuffers.SpecificHeats[g] = sh;
            _shadowLindaBuffers.SpecificHeats[g] = sh;
            _monstermosBuffers.SpecificHeats[g] = sh;
            _shadowMonstermosBuffers.SpecificHeats[g] = sh;
        }

        var count = _gasReactions.Length;
        _reactionCount = count;
        _lindaBuffers.EnsureReactionCapacity(Math.Max(1, count));
        _shadowLindaBuffers.EnsureReactionCapacity(Math.Max(1, count));

        for (var r = 0; r < count; r++)
        {
            var proto = _gasReactions[r];
            var hdr = new RawReactionHeader
            {
                MinTemp = proto.MinimumTemperatureRequirement,
                MaxTemp = proto.MaximumTemperatureRequirement,
                MinEnergy = proto.MinimumEnergyRequirement,
                Pad = 0,
            };
            _lindaBuffers.Reactions[r] = hdr;
            _shadowLindaBuffers.Reactions[r] = hdr;

            var rb = r * AtmosSoAFlags.GasStride;
            var reqLen = Math.Min(AtmosSoAFlags.GasCount, proto.MinimumRequirements.Length);
            for (var g = 0; g < AtmosSoAFlags.GasStride; g++)
            {
                var req = g < reqLen ? proto.MinimumRequirements[g] : 0f;
                _lindaBuffers.ReactionMinReqs[rb + g] = req;
                _shadowLindaBuffers.ReactionMinReqs[rb + g] = req;
            }
        }
    }

    internal GasMixture GetHotspotScratch(float volume, float temperature)
    {
        var scratch = _hotspotScratch;
        if (scratch == null)
        {
            scratch = new GasMixture(volume) { Temperature = temperature };
            _hotspotScratch = scratch;
            return scratch;
        }

        scratch.Volume = volume;
        scratch.Temperature = temperature;
        Array.Clear(scratch.Moles);
        scratch.ReactionResults[0] = 0f;
        return scratch;
    }

    internal float TransferMoles(GasMixture source, GasMixture? destination, float amount)
    {
        var totalMoles = source.TotalMoles;
        return TransferRatio(source, destination, totalMoles > 0f ? amount / totalMoles : 0f);
    }

    internal float TransferRatio(GasMixture source, GasMixture? destination, float ratio)
    {
        Span<float> removed = stackalloc float[AtmosSoAFlags.GasStride];
        if (ratio <= 0f || float.IsNaN(ratio))
        {
            // Merge applies the minimum heat capacity even for an empty sample.
            if (destination != null)
            {
                removed.Clear();
                MergeSpanInto(destination, removed, source.Temperature);
            }
            return 0f;
        }
        if (ratio > 1f)
            ratio = 1f;

        var srcMoles = source.Moles;
        var sImm = source.Immutable;
        var totalRemoved = 0f;
        var remHc = 0f;
        var gasLimit = Math.Min(AtmosSoAFlags.GasCount, GasSpecificHeats.Length);

        for (var g = 0; g < AtmosSoAFlags.GasStride; g++)
        {
            var cur = srcMoles[g];
            var rem = cur * ratio;
            if (!sImm)
            {
                var left = cur - rem;
                if (left < Atmospherics.GasMinMoles || float.IsNaN(left))
                    left = 0f;
                srcMoles[g] = left;
            }
            if (rem < Atmospherics.GasMinMoles || float.IsNaN(rem))
                rem = 0f;
            removed[g] = rem;
            totalRemoved += rem;
            if (g < gasLimit)
                remHc += rem * GasSpecificHeats[g];
        }

        if (destination != null && !destination.Immutable)
        {
            var srcT = source.Temperature;
            var dstT = destination.Temperature;
            if (MathF.Abs(dstT - srcT) > Atmospherics.MinimumTemperatureDeltaToConsider)
            {
                var dstHc = GetHeatCapacity(destination);
                var giverHc = MathF.Max(remHc, Atmospherics.MinimumHeatCapacity);
                var combinedHc = dstHc + giverHc;
                if (combinedHc > Atmospherics.MinimumHeatCapacity)
                    destination.Temperature = (srcT * giverHc + dstT * dstHc) / combinedHc;
            }

            var dstMoles = destination.Moles;
            for (var g = 0; g < AtmosSoAFlags.GasStride; g++)
                dstMoles[g] += removed[g];
        }

        return totalRemoved;
    }

    internal void MergeSpanInto(GasMixture destination, ReadOnlySpan<float> giverMoles, float giverTemp)
    {
        if (destination.Immutable)
            return;

        var dstT = destination.Temperature;
        if (MathF.Abs(dstT - giverTemp) > Atmospherics.MinimumTemperatureDeltaToConsider)
        {
            var dstHc = GetHeatCapacity(destination);
            var giverHc = 0f;
            var gasLimit = Math.Min(AtmosSoAFlags.GasCount, GasSpecificHeats.Length);
            for (var g = 0; g < gasLimit; g++)
                giverHc += giverMoles[g] * GasSpecificHeats[g];
            giverHc = MathF.Max(giverHc, Atmospherics.MinimumHeatCapacity);
            var combinedHc = dstHc + giverHc;
            if (combinedHc > Atmospherics.MinimumHeatCapacity)
                destination.Temperature = (giverTemp * giverHc + dstT * dstHc) / combinedHc;
        }

        var dstMoles = destination.Moles;
        for (var g = 0; g < AtmosSoAFlags.GasStride; g++)
            dstMoles[g] += giverMoles[g];
    }

    internal bool ScrubDirectWithMoved(
        GasMixture source,
        GasMixture destination,
        float ratio,
        HashSet<Gas> filterGases,
        bool siphon,
        out bool moved)
    {
        moved = false;
        if (ratio <= 0f || float.IsNaN(ratio))
            return false;
        if (ratio > 1f)
            ratio = 1f;

        Span<float> removed = stackalloc float[AtmosSoAFlags.GasStride];
        var srcMoles = source.Moles;
        var sImm = source.Immutable;
        var srcT = source.Temperature;
        var totalRemoved = 0f;

        for (var g = 0; g < AtmosSoAFlags.GasStride; g++)
        {
            var cur = srcMoles[g];
            var rem = cur * ratio;
            if (!sImm)
            {
                var left = cur - rem;
                if (left < Atmospherics.GasMinMoles || float.IsNaN(left))
                    left = 0f;
                srcMoles[g] = left;
            }
            if (rem < Atmospherics.GasMinMoles || float.IsNaN(rem))
                rem = 0f;
            removed[g] = rem;
            totalRemoved += rem;
        }

        if (MathHelper.CloseToPercent(totalRemoved, 0f))
            return false;

        if (siphon)
        {
            moved = true;
            MergeSpanInto(destination, removed, srcT);
        }
        else
        {
            Span<float> scrubbed = stackalloc float[AtmosSoAFlags.GasStride];
            scrubbed.Clear();
            foreach (var gas in filterGases)
            {
                var id = (int)gas;
                scrubbed[id] = removed[id];
                moved |= removed[id] > 0f;
                removed[id] = 0f;
            }

            // Even an empty filtered sample participates in the baseline thermal merge.
            MergeSpanInto(destination, scrubbed, srcT);
            MergeSpanInto(source, removed, srcT);
        }

        return true;
    }

    internal bool EqualizePassiveVent(GasMixture inlet, GasMixture env)
    {
        var inletVol = inlet.Volume;
        var envVol = env.Volume;
        var totalVol = inletVol + envVol;
        if (totalVol <= 0f)
            return false;

        var inletT = inlet.Temperature;
        var envT = env.Temperature;
        var gasLimit = Math.Min(AtmosSoAFlags.GasCount, GasSpecificHeats.Length);

        Span<float> mergeBuf = stackalloc float[AtmosSoAFlags.GasStride];
        var mergeTemp = Atmospherics.TCMB;
        var mergeHc = Atmospherics.MinimumHeatCapacity;
        var anyGas = false;

        // Remove ratio 1 from inlet and merge into mergeBuf.
        {
            var m = inlet.Moles;
            var imm = inlet.Immutable;
            var giverHc = 0f;
            for (var g = 0; g < AtmosSoAFlags.GasStride; g++)
            {
                var cur = m[g];
                var rem = (cur < Atmospherics.GasMinMoles || float.IsNaN(cur)) ? 0f : cur;
                if (!imm)
                    m[g] = 0f;
                mergeBuf[g] = rem;
                if (rem > 0f)
                    anyGas = true;
                if (g < gasLimit)
                    giverHc += rem * GasSpecificHeats[g];
            }
            giverHc = MathF.Max(giverHc, Atmospherics.MinimumHeatCapacity);
            if (MathF.Abs(mergeTemp - inletT) > Atmospherics.MinimumTemperatureDeltaToConsider)
            {
                var combinedHc = mergeHc + giverHc;
                if (combinedHc > Atmospherics.MinimumHeatCapacity)
                    mergeTemp = (inletT * giverHc + mergeTemp * mergeHc) / combinedHc;
            }
            mergeHc = 0f;
            for (var g = 0; g < gasLimit; g++)
                mergeHc += mergeBuf[g] * GasSpecificHeats[g];
            mergeHc = MathF.Max(mergeHc, Atmospherics.MinimumHeatCapacity);
        }

        // Remove ratio 1 from env and merge into mergeBuf.
        {
            var m = env.Moles;
            var imm = env.Immutable;
            var giverHc = 0f;
            Span<float> envRem = stackalloc float[AtmosSoAFlags.GasStride];
            for (var g = 0; g < AtmosSoAFlags.GasStride; g++)
            {
                var cur = m[g];
                var rem = (cur < Atmospherics.GasMinMoles || float.IsNaN(cur)) ? 0f : cur;
                if (!imm)
                    m[g] = 0f;
                envRem[g] = rem;
                if (rem > 0f)
                    anyGas = true;
                if (g < gasLimit)
                    giverHc += rem * GasSpecificHeats[g];
            }
            giverHc = MathF.Max(giverHc, Atmospherics.MinimumHeatCapacity);
            if (MathF.Abs(mergeTemp - envT) > Atmospherics.MinimumTemperatureDeltaToConsider)
            {
                var combinedHc = mergeHc + giverHc;
                if (combinedHc > Atmospherics.MinimumHeatCapacity)
                    mergeTemp = (envT * giverHc + mergeTemp * mergeHc) / combinedHc;
            }
            for (var g = 0; g < AtmosSoAFlags.GasStride; g++)
                mergeBuf[g] += envRem[g];
        }

        var inletRatio = Math.Clamp(inletVol / totalVol, 0f, 1f);
        Span<float> toInlet = stackalloc float[AtmosSoAFlags.GasStride];
        for (var g = 0; g < AtmosSoAFlags.GasStride; g++)
        {
            var cur = mergeBuf[g];
            var rem = cur * inletRatio;
            var left = cur - rem;
            if (left < Atmospherics.GasMinMoles || float.IsNaN(left))
                left = 0f;
            if (rem < Atmospherics.GasMinMoles || float.IsNaN(rem))
                rem = 0f;
            toInlet[g] = rem;
            mergeBuf[g] = left;
        }

        MergeSpanInto(inlet, toInlet, mergeTemp);
        MergeSpanInto(env, mergeBuf, mergeTemp);
        return anyGas;
    }

    internal bool ExtractVolumeToScratch(GasMixture source, float volume, GasMixture scratch)
    {
        scratch.Volume = source.Volume;
        scratch.ReactionResults[0] = 0f;
        var ratio = source.Volume > 0f ? volume / source.Volume : 0f;
        if (ratio <= 0f || float.IsNaN(ratio))
        {
            Array.Clear(scratch.Moles);
            return false;
        }
        if (ratio > 1f)
            ratio = 1f;

        var srcMoles = source.Moles;
        var dstMoles = scratch.Moles;
        var sImm = source.Immutable;
        var any = false;
        for (var g = 0; g < AtmosSoAFlags.GasStride; g++)
        {
            var cur = srcMoles[g];
            var rem = cur * ratio;
            if (!sImm)
            {
                var left = cur - rem;
                if (left < Atmospherics.GasMinMoles || float.IsNaN(left))
                    left = 0f;
                srcMoles[g] = left;
            }
            if (rem < Atmospherics.GasMinMoles || float.IsNaN(rem))
                rem = 0f;
            dstMoles[g] = rem;
            if (rem > 0f)
                any = true;
        }
        return any;
    }

    internal void ExciteContainingTile(
        EntityUid uid,
        Entity<GridAtmosphereComponent?, GasTileOverlayComponent?>? grid)
    {
        var pos = _transformSystem.GetGridTilePositionOrDefault(uid);
        ExciteTile(grid, pos);
    }

    internal bool HasZAtmosCandidates => _zAtmosVerticalTransferTileRefs.Count > 0;

    internal void ExciteTile(
        Entity<GridAtmosphereComponent?, GasTileOverlayComponent?>? grid,
        Vector2i tilePos)
    {
        if (grid is { } gridEnt
            && _atmosQuery.Resolve(gridEnt, ref gridEnt.Comp1, false)
            && gridEnt.Comp1.Tiles.TryGetValue(tilePos, out var tile))
        {
            AddActiveTile(gridEnt.Comp1, tile);
            InvalidateVisuals((gridEnt.Owner, gridEnt.Comp2), tilePos);
        }
    }

    private void PackOriginalBatch(
        LindaSoABuffers buf,
        GridAtmosphereComponent atmosphere,
        out int tileCount,
        out int activeCount,
        out int initialGroupCount,
        out int maxGroups)
    {
        var stamp = NextTilePackStamp();
        activeCount = Math.Min(atmosphere.CurrentRunTiles.Count, LagCheckIterations + 1);
        var localTileCount = 0;
        var localGroupCount = 0;
        _lindaGroupMap.Clear();

        // AssignSlot only visits active tiles and their immediate neighbors.
        var maxTiles = activeCount * (1 + Atmospherics.Directions);
        buf.EnsureTileCapacity(maxTiles);
        EnsureLindaTileObjCapacity(maxTiles);

        int AssignSlot(TileAtmosphere t)
        {
            if (t.NativeStamp == stamp)
                return t.NativeSlot;

            var s = localTileCount++;
            t.NativeStamp = stamp;
            t.NativeSlot = s;
            _lindaSlotTiles[s] = t;

            var air = t.Air;
            byte flags = 0;
            if (t.Space)
                flags |= AtmosSoAFlags.TileSpace;
            if (t.Excited)
                flags |= AtmosSoAFlags.TileExcited;

            // Pirate: transfer the complete Blood row, including both padding lanes.
            var mBase = s * AtmosSoAFlags.GasStride;
            if (air != null)
            {
                flags |= AtmosSoAFlags.TileHasAir;
                if (air.Immutable)
                    flags |= AtmosSoAFlags.TileImmutable;

                air.Moles.AsSpan(0, AtmosSoAFlags.GasStride).CopyTo(buf.Moles.AsSpan(mBase, AtmosSoAFlags.GasStride));
                buf.Temp[s] = air.Temperature;
                buf.Vol[s] = air.Volume;

                var arch = t.AirArchived;
                if (arch != null)
                {
                    arch.Moles.AsSpan(0, AtmosSoAFlags.GasStride).CopyTo(buf.ArchivedMoles.AsSpan(mBase, AtmosSoAFlags.GasStride));
                    buf.ArchivedTemp[s] = arch.Temperature;
                }
                else
                {
                    buf.ArchivedMoles.AsSpan(mBase, AtmosSoAFlags.GasStride).Clear();
                    buf.ArchivedTemp[s] = Atmospherics.TCMB;
                }
            }
            else
            {
                buf.Moles.AsSpan(mBase, AtmosSoAFlags.GasStride).Clear();
                buf.ArchivedMoles.AsSpan(mBase, AtmosSoAFlags.GasStride).Clear();
                buf.Temp[s] = Atmospherics.TCMB;
                buf.ArchivedTemp[s] = Atmospherics.TCMB;
                buf.Vol[s] = Atmospherics.CellVolume;
            }

            buf.TileFlags[s] = flags;
            buf.AdjBits[s] = (byte)((int)t.AdjacentBits & 0x0F); // Clear the activation result bits.
            buf.CurrentCycle[s] = t.CurrentCycle;
            buf.ArchivedCycle[s] = t.ArchivedCycle;
            buf.LastShare[s] = t.LastShare;
            buf.PressureDiff[s] = t.PressureDifference;
            buf.PressureDir[s] = (byte)t.PressureDirection;

            var eg = t.ExcitedGroup;
            if (eg != null && !eg.Disposed)
            {
                if (!_lindaGroupMap.TryGetValue(eg, out var gid))
                {
                    gid = localGroupCount++;
                    _lindaGroupMap[eg] = gid;
                    EnsureLindaGroupObjCapacity(localGroupCount);
                    _lindaSlotGroups[gid] = eg;
                }
                buf.GroupId[s] = gid;
            }
            else
            {
                buf.GroupId[s] = -1;
            }

            var ab = s * 4;
            buf.AdjSlots[ab + 0] = AtmosSoAFlags.InvalidSlot;
            buf.AdjSlots[ab + 1] = AtmosSoAFlags.InvalidSlot;
            buf.AdjSlots[ab + 2] = AtmosSoAFlags.InvalidSlot;
            buf.AdjSlots[ab + 3] = AtmosSoAFlags.InvalidSlot;
            return s;
        }

        // First assign active tiles so their slots are dense at 0..activeCount-1.
        var aIdx = 0;
        foreach (var tile in atmosphere.CurrentRunTiles)
        {
            var slot = AssignSlot(tile);
            buf.ActiveSlots[aIdx++] = (uint)slot;
            if (aIdx == activeCount)
                break;
        }

        // Assign neighbors for every active tile (slot indices 0..activeCount-1).
        for (var i = 0; i < activeCount; i++)
        {
            var slot = (int)buf.ActiveSlots[i];
            var tile = _lindaSlotTiles[slot];
            var adjBits = (byte)tile.AdjacentBits;
            var ab = slot * 4;
            for (var d = 0; d < 4; d++)
            {
                if ((adjBits & (1 << d)) == 0)
                    continue;
                var nb = tile.AdjacentTiles[d];
                if (nb == null)
                    continue;
                buf.AdjSlots[ab + d] = (uint)AssignSlot(nb);
            }
        }

        tileCount = localTileCount;
        initialGroupCount = localGroupCount;
        maxGroups = initialGroupCount + tileCount;
        buf.EnsureGroupCapacity(Math.Max(1, maxGroups));
        EnsureLindaGroupObjCapacity(Math.Max(1, maxGroups));

        for (var g = 0; g < initialGroupCount; g++)
        {
            buf.GroupParent[g] = g;
            buf.GroupSize[g] = _lindaSlotGroups[g]!.Tiles.Count;
            buf.GroupFlags[g] = 0;
        }
    }

    private void PackLindaBatch(
        LindaSoABuffers buf,
        GridAtmosphereComponent atmosphere,
        out int tileCount,
        out int activeCount,
        out int initialGroupCount,
        out int maxGroups)
    {
        var stamp = NextTilePackStamp();
        activeCount = Math.Min(atmosphere.CurrentRunTiles.Count, LagCheckIterations + 1);
        var localTileCount = 0;
        var localGroupCount = 0;
        _lindaGroupMap.Clear();

        // AssignSlot only visits active tiles and their immediate neighbors.
        var maxTiles = activeCount * (1 + Atmospherics.Directions);
        buf.EnsureTileCapacity(maxTiles);
        EnsureLindaTileObjCapacity(maxTiles);

        var fireCount = atmosphere.UpdateCounter;
        // Pirate: shadow follows the full reaction graph. Without Monstermos even
        // untouched neighbours may carry pressure updates during scatter.
        var compact = MonstermosEqualization && !ReferenceEquals(buf, _shadowLindaBuffers);

        int AssignSlot(TileAtmosphere t, bool active)
        {
            if (t.NativeStamp == stamp)
                return t.NativeSlot;

            // Keep group IDs in first-encounter order even for skipped neighbours.
            // Group merges are replayed in ID order after Blood finishes.
            var gid = -1;
            var eg = t.ExcitedGroup;
            if (eg != null && !eg.Disposed && !_lindaGroupMap.TryGetValue(eg, out gid))
            {
                gid = localGroupCount++;
                _lindaGroupMap[eg] = gid;
                EnsureLindaGroupObjCapacity(localGroupCount);
                _lindaSlotGroups[gid] = eg;
            }

            t.NativeStamp = stamp;
            // LINDA counts all open directions but never exchanges gas with a tile
            // already processed this cycle. Leave AdjBits intact for the divisor.
            if (compact && !active && t.CurrentCycle >= fireCount)
                return t.NativeSlot = -1;

            var s = localTileCount++;
            t.NativeSlot = s;
            buf.GroupId[s] = gid;
            _lindaSlotTiles[s] = t;

            var air = t.Air;
            byte flags = 0;
            if (t.Space)
                flags |= AtmosSoAFlags.TileSpace;
            if (t.Excited)
                flags |= AtmosSoAFlags.TileExcited;

            // Pirate: transfer the complete Blood row, including both padding lanes.
            var mBase = s * AtmosSoAFlags.GasStride;
            if (air != null)
            {
                flags |= AtmosSoAFlags.TileHasAir;
                if (air.Immutable)
                    flags |= AtmosSoAFlags.TileImmutable;

                air.Moles.AsSpan(0, AtmosSoAFlags.GasStride).CopyTo(buf.Moles.AsSpan(mBase, AtmosSoAFlags.GasStride));
                buf.Temp[s] = air.Temperature;
                buf.Vol[s] = air.Volume;

                // Both solvers archive neighbours before use. Only an active tile
                // already archived this cycle can need the existing snapshot.
                if (active && t.ArchivedCycle >= fireCount)
                {
                    var arch = t.AirArchived;
                    if (arch != null)
                    {
                        arch.Moles.AsSpan(0, AtmosSoAFlags.GasStride).CopyTo(buf.ArchivedMoles.AsSpan(mBase, AtmosSoAFlags.GasStride));
                        buf.ArchivedTemp[s] = arch.Temperature;
                    }
                    else
                    {
                        buf.ArchivedMoles.AsSpan(mBase, AtmosSoAFlags.GasStride).Clear();
                        buf.ArchivedTemp[s] = Atmospherics.TCMB;
                    }
                }
            }
            else
            {
                buf.Moles.AsSpan(mBase, AtmosSoAFlags.GasStride).Clear();
                buf.ArchivedMoles.AsSpan(mBase, AtmosSoAFlags.GasStride).Clear();
                buf.Temp[s] = Atmospherics.TCMB;
                buf.ArchivedTemp[s] = Atmospherics.TCMB;
                buf.Vol[s] = Atmospherics.CellVolume;
            }

            buf.TileFlags[s] = flags;
            buf.AdjBits[s] = (byte)((int)t.AdjacentBits & 0x0F); // Clear the activation result bits.
            buf.CurrentCycle[s] = t.CurrentCycle;
            buf.ArchivedCycle[s] = t.ArchivedCycle;
            buf.LastShare[s] = t.LastShare;
            buf.PressureDiff[s] = t.PressureDifference;
            buf.PressureDir[s] = (byte)t.PressureDirection;

            var ab = s * 4;
            buf.AdjSlots[ab + 0] = AtmosSoAFlags.InvalidSlot;
            buf.AdjSlots[ab + 1] = AtmosSoAFlags.InvalidSlot;
            buf.AdjSlots[ab + 2] = AtmosSoAFlags.InvalidSlot;
            buf.AdjSlots[ab + 3] = AtmosSoAFlags.InvalidSlot;
            return s;
        }

        // First assign active tiles so their slots are dense at 0..activeCount-1.
        var aIdx = 0;
        foreach (var tile in atmosphere.CurrentRunTiles)
        {
            var slot = AssignSlot(tile, active: true);
            buf.ActiveSlots[aIdx++] = (uint)slot;
            if (aIdx == activeCount)
                break;
        }

        // Assign neighbors for every active tile (slot indices 0..activeCount-1).
        for (var i = 0; i < activeCount; i++)
        {
            var slot = (int)buf.ActiveSlots[i];
            var tile = _lindaSlotTiles[slot];
            var adjBits = (byte)tile.AdjacentBits;
            var ab = slot * 4;
            for (var d = 0; d < 4; d++)
            {
                if ((adjBits & (1 << d)) == 0)
                    continue;
                var nb = tile.AdjacentTiles[d];
                if (nb == null)
                    continue;
                buf.AdjSlots[ab + d] = unchecked((uint)AssignSlot(nb, active: false));
            }
        }

        tileCount = localTileCount;
        initialGroupCount = localGroupCount;
        maxGroups = initialGroupCount + tileCount;
        buf.EnsureGroupCapacity(Math.Max(1, maxGroups));
        EnsureLindaGroupObjCapacity(Math.Max(1, maxGroups));

        for (var g = 0; g < initialGroupCount; g++)
        {
            buf.GroupParent[g] = g;
            buf.GroupSize[g] = _lindaSlotGroups[g]!.Tiles.Count;
            buf.GroupFlags[g] = 0;
        }
    }

    // Pirate: check only the gas slots that will be written to the live grid.
    internal static bool ValidGasOutput(float[] moles, float temperature, int slot)
    {
        if (!float.IsFinite(temperature))
            return false;

        var row = moles.AsSpan(slot * AtmosSoAFlags.GasStride, AtmosSoAFlags.GasStride);
        // Pirate: ordered comparisons reject NaNs and both infinities, including in padding.
        if (Vector256.IsHardwareAccelerated && AtmosSoAFlags.GasStride % Vector256<float>.Count == 0)
        {
            foreach (var amounts in MemoryMarshal.Cast<float, Vector256<float>>(row))
            {
                if (!Vector256.GreaterThanOrEqualAll(amounts, Vector256<float>.Zero) ||
                    !Vector256.LessThanOrEqualAll(amounts, Vector256.Create(float.MaxValue)))
                    return false;
            }
            return true;
        }

        foreach (var amount in row)
        {
            if (!float.IsFinite(amount) || amount < 0f)
                return false;
        }
        return true;
    }

    private static bool ValidMonstermosOutput(MonstermosSoABuffers buf, int tileCount)
    {
        var modified = 0;
        var pressures = 0;
        for (var i = 0; i < tileCount; i++)
        {
            if ((buf.TileFlags[i] & AtmosSoAFlags.TileModified) != 0)
            {
                if (!ValidGasOutput(buf.Moles, buf.Temp[i], i))
                    return false;
                modified++;
            }
            if (buf.PressureDir[i] == 0)
                continue;
            if (buf.PressureDir[i] is not (1 or 2 or 4 or 8) || !float.IsFinite(buf.PressureDiff[i]))
                return false;
            pressures++;
        }
        return buf.OutCounts[0] == modified && buf.OutCounts[1] == pressures;
    }

    // Pirate: reject an incomplete batch before any live tile or group is changed.
    private static bool ValidLindaOutput(LindaSoABuffers buf, int tileCount, int activeCount,
        int initialGroupCount, int maxGroups)
    {
        if (buf.OutCounts[1] > activeCount || buf.OutCounts[2] > maxGroups - initialGroupCount ||
            buf.OutCounts[3] > activeCount * Atmospherics.Directions)
            return false;

        var groups = initialGroupCount + (int)buf.OutCounts[2];
        var modified = 0;
        var reactions = 0;
        for (var i = 0; i < tileCount; i++)
        {
            if (buf.GroupId[i] < -1 || buf.GroupId[i] >= groups)
                return false;
            var flags = buf.TileFlags[i];
            // Active slots are dense and the solver emits at most one reaction each, in order.
            if (i < activeCount && (buf.ActiveSlots[i] != i ||
                ((flags & AtmosSoAFlags.TileHasAir) != 0 && (flags & AtmosSoAFlags.TileModified) == 0)))
                return false;
            var activations = buf.AdjBits[i] >> 4;
            if (activations != 0 && (i >= activeCount || (activations & buf.AdjBits[i]) != activations))
                return false;
            while (activations != 0)
            {
                var d = System.Numerics.BitOperations.TrailingZeroCount((uint) activations);
                activations &= activations - 1;
                var neighbour = buf.AdjSlots[i * 4 + d];
                if (neighbour >= tileCount || (buf.TileFlags[neighbour] & AtmosSoAFlags.TileActivated) == 0)
                    return false;
            }
            if ((flags & AtmosSoAFlags.TileNeedsReact) != 0 &&
                (i >= activeCount || reactions >= buf.OutCounts[1] || buf.OutReactTiles[reactions++] != i))
                return false;
            if (buf.PressureDir[i] is not (0 or 1 or 2 or 4 or 8) || !float.IsFinite(buf.PressureDiff[i]))
                return false;
            if ((flags & AtmosSoAFlags.TileModified) == 0)
                continue;
            if (!ValidGasOutput(buf.Moles, buf.Temp[i], i) ||
                !ValidGasOutput(buf.ArchivedMoles, buf.ArchivedTemp[i], i) ||
                !float.IsFinite(buf.LastShare[i]))
                return false;
            modified++;
        }
        if (modified != buf.OutCounts[0] || reactions != buf.OutCounts[1])
            return false;
        for (var i = 0; i < groups; i++)
        {
            var root = i;
            for (var depth = 0; buf.GroupParent[root] != root; depth++)
            {
                root = buf.GroupParent[root];
                if ((uint)root >= (uint)groups || depth >= groups)
                    return false;
            }
            buf.GroupParent[i] = root;
        }
        return true;
    }

    private static bool ValidPressureOutput(DeltaPressureSoABuffers buf, int count)
    {
        if (buf.OutCount[0] > count)
            return false;
        for (var i = 0; i < buf.OutCount[0]; i++)
        {
            ref readonly var candidate = ref buf.OutCandidates[i];
            // The kernel emits one ordered pass over the batch. Reject duplicate damage.
            if (candidate.EntityIndex >= count ||
                (i > 0 && candidate.EntityIndex <= buf.OutCandidates[i - 1].EntityIndex) ||
                !float.IsFinite(candidate.MaxPressure) || !float.IsFinite(candidate.MaxDelta))
                return false;
        }
        return true;
    }

    private static int FindLindaGroupRoot(int[] parent, int id)
    {
        if (id < 0)
            return -1;
        var cur = id;
        while (parent[cur] != cur)
            cur = parent[cur];
        return cur;
    }

    // Keep the original queue intact until a whole batch commits. On failure the baseline
    // can finish the remaining work without replaying any earlier callbacks.
    private int _originalCount;
    private int _originalActive;
    private int _originalGroups;
    private readonly TileAtmosphere[] _originalTiles = new TileAtmosphere[256];
    private readonly ExcitedGroup?[] _originalExcited = new ExcitedGroup?[256];

    private void PrepareReference(GridAtmosphereComponent atmosphere)
    {
        var a = _shadowLindaBuffers;
        PackOriginalBatch(a, atmosphere, out _originalCount, out _originalActive, out _originalGroups, out var max);
        Array.Copy(_lindaSlotTiles, _originalTiles, _originalCount);
        Array.Copy(_lindaSlotGroups, _originalExcited, _originalGroups);
        Array.Clear(_lindaSlotTiles, 0, _originalCount);
        Array.Clear(_lindaSlotGroups, 0, max);
        var args = a.BuildArgs(_originalCount, _originalActive, _originalGroups, max, _reactionCount,
            atmosphere.UpdateCounter, MonstermosEqualization, ExcitedGroups, Superconduction, validateIndices: true);
        Array.Fill(a.OutCounts, uint.MaxValue);
        args.Flags |= AtmosSoAFlags.TickLindaActivations;
        if (_nativeLindaStep!(ref args) != 0 || _readTrap?.Invoke() is > 0 ||
            !ValidLindaOutput(a, _originalCount, _originalActive, _originalGroups, max))
            throw new InvalidOperationException("Reference LINDA failed");
    }

    private void VerifyBatch(LindaSoABuffers b, int count, int active, int groups, int fireCount)
    {
        var a = _shadowLindaBuffers;
        if (active != _originalActive || groups != _originalGroups || !a.OutCounts.AsSpan().SequenceEqual(b.OutCounts)
            || !a.OutReactTiles.AsSpan(0, (int)a.OutCounts[1]).SequenceEqual(b.OutReactTiles.AsSpan(0, (int)b.OutCounts[1])))
            throw new InvalidOperationException("Batch counts, reactions or order changed");
        for (var g = 0; g < groups + (int)a.OutCounts[2]; g++)
        {
            if (g < groups && !ReferenceEquals(_originalExcited[g], _lindaSlotGroups[g]) ||
                a.GroupFlags[g] != b.GroupFlags[g] || a.GroupParent[g] != b.GroupParent[g] || a.GroupSize[g] != b.GroupSize[g])
                throw new InvalidOperationException("Group changed");
        }
        var j = 0;
        for (var i = 0; i < _originalCount; i++)
        {
            if (j >= count || !ReferenceEquals(_originalTiles[i], _lindaSlotTiles[j]))
            {
                if (!MonstermosEqualization || i < active || a.CurrentCycle[i] < fireCount ||
                    (a.TileFlags[i] & (AtmosSoAFlags.TileModified | AtmosSoAFlags.TileActivated | AtmosSoAFlags.TileNeedsReact)) != 0)
                    throw new InvalidOperationException("Dropped live slot");
                continue;
            }
            if (a.GroupId[i] != b.GroupId[j] || a.CurrentCycle[i] != b.CurrentCycle[j] ||
                a.ArchivedCycle[i] != b.ArchivedCycle[j] || a.TileFlags[i] != b.TileFlags[j] ||
                a.AdjBits[i] != b.AdjBits[j] || a.PressureDir[i] != b.PressureDir[j] ||
                !Equal(a.PressureDiff[i],b.PressureDiff[j]) || !Equal(a.Temp[i],b.Temp[j]) ||
                !Equal(a.LastShare[i],b.LastShare[j]) || !Row(a.Moles, i, b.Moles, j))
                throw new InvalidOperationException("Slot state changed");
            if ((a.TileFlags[i] & AtmosSoAFlags.TileModified) != 0 &&
                (!Row(a.ArchivedMoles, i, b.ArchivedMoles, j) || !Equal(a.ArchivedTemp[i],b.ArchivedTemp[j])))
                throw new InvalidOperationException("Archived gas changed");
            for (var d = 0; d < 4 && i < active; d++)
            {
                if ((a.AdjBits[i] & (16 << d)) != 0 && !ReferenceEquals(_originalTiles[a.AdjSlots[4*i+d]], _lindaSlotTiles[b.AdjSlots[4*j+d]]))
                    throw new InvalidOperationException("Activation order changed");
            }
            j++;
        }
        if (j != count) throw new InvalidOperationException("Added new slots");
        BenchCounter.Marks[70]++;
        BenchCounter.Marks[71] += _originalCount;
        BenchCounter.Marks[72] += _originalCount - count;
        static bool Equal(float x, float y) => BitConverter.SingleToInt32Bits(x) == BitConverter.SingleToInt32Bits(y);
        static bool Row(float[] x, int i, float[] y, int j) =>
            MemoryMarshal.AsBytes(x.AsSpan(16*i,16)).SequenceEqual(MemoryMarshal.AsBytes(y.AsSpan(16*j,16)));
    }

    private bool ProcessLindaBatches(
        Entity<GridAtmosphereComponent, GasTileOverlayComponent, MapGridComponent, TransformComponent> ent,
        int mode)
    {
        var atmosphere = ent.Comp1;
        var queue = atmosphere.CurrentRunTiles;
        var buf = mode == 1 ? _shadowLindaBuffers : _lindaBuffers;
        while (queue.Count > 0)
        {
            int tileCount, activeCount, initialGroupCount, maxGroups;
            if (BenchCounter.VerifyGas && mode == 2)
                PrepareReference(atmosphere);
            var beforePack = CpuClock.GetTimestamp();
            if (BenchCounter.FastGas)
                PackLindaBatch(buf, atmosphere, out tileCount, out activeCount, out initialGroupCount, out maxGroups);
            else
                PackOriginalBatch(buf, atmosphere, out tileCount, out activeCount, out initialGroupCount, out maxGroups);
            BenchCounter.Marks[51] += CpuClock.GetTimestamp() - beforePack;
            BenchCounter.Marks[42]++;
            BenchCounter.Marks[43] += activeCount;
            BenchCounter.Marks[44] += tileCount;
            BenchCounter.Marks[45] += initialGroupCount;
            var completed = true;
            try
            {
                if (mode == 1)
                    ProcessActiveTilesShadow(ent, buf, tileCount, activeCount, initialGroupCount, maxGroups);
                else
                    completed = ProcessActiveTilesNative(ent, buf, tileCount, activeCount, initialGroupCount, maxGroups, mode == 2);
            }
            finally
            {
                Array.Clear(_lindaSlotTiles, 0, tileCount);
                Array.Clear(_lindaSlotGroups, 0, maxGroups);
                _lindaGroupMap.Clear();
            }

            if (!completed)
                return ProcessActiveTilesBaseline(ent);

            for (var i = 0; i < activeCount; i++)
                queue.Dequeue();
            // Pirate: never defer a completed LINDA stage just to resume an empty queue.
            if (queue.Count > 0 && _simulationStopwatch.Elapsed.TotalMilliseconds >= AtmosMaxProcessTime)
                return false;
        }
        return true;
    }

    private bool ProcessActiveTilesNative(
        Entity<GridAtmosphereComponent, GasTileOverlayComponent, MapGridComponent, TransformComponent> ent,
        LindaSoABuffers buf,
        int tileCount,
        int activeCount,
        int initialGroupCount,
        int maxGroups,
        bool useBlood)
    {
        var atmosphere = ent.Comp1;
        var fireCount = atmosphere.UpdateCounter;
        if (useBlood)
        {
            var args = buf.BuildArgs(
                tileCount,
                activeCount,
                initialGroupCount,
                maxGroups,
                _reactionCount,
                fireCount,
                MonstermosEqualization,
                ExcitedGroups,
                Superconduction,
                validateIndices: true);
            Array.Fill(buf.OutCounts, uint.MaxValue);
            args.Flags |= AtmosSoAFlags.TickLindaActivations;
            var beforeBlood = CpuClock.GetTimestamp();
            var rc = _nativeLindaStep!(ref args);
            var afterBlood = CpuClock.GetTimestamp();
            if (_readTrap?.Invoke() is > 0 || (rc == 0 && !ValidLindaOutput(buf, tileCount, activeCount, initialGroupCount, maxGroups)))
                rc = -1;
            if (rc != 0)
            {
                _nativeFallbacks++;
                if (!_nativeFailureLogged)
                {
                    _nativeFailureLogged = true;
                    Log.Error($"atmos_core_linda_step returned {rc}; falling back to C# baseline.");
                }
                return false;
            }
            BenchCounter.Marks[53] += CpuClock.GetTimestamp() - afterBlood;
            BenchCounter.Marks[52] += afterBlood - beforeBlood;
            BenchCounter.Marks[47] += buf.OutCounts[0];
            if (BenchCounter.VerifyGas)
                VerifyBatch(buf, tileCount, activeCount, initialGroupCount, fireCount);
            _nativeLindaRuns++;
        }
        else
        {
            AtmosSoASolver.LindaStep(
                buf,
                tileCount,
                activeCount,
                initialGroupCount,
                maxGroups,
                _reactionCount,
                fireCount,
                MonstermosEqualization,
                ExcitedGroups,
                Superconduction);
            _csharpSoALindaRuns++;
        }

        var beforeScatter = CpuClock.GetTimestamp();
        var pendingActivations = 0;
        var newGroups = (int)buf.OutCounts[2];
        var totalGroups = initialGroupCount + newGroups;

        // 1. Scatter modified tile gases, temps, cycles, lastShare, and optional pressure diffs.
        for (var s = 0; s < tileCount; s++)
        {
            var tf = buf.TileFlags[s];
            if ((tf & AtmosSoAFlags.TileActivated) != 0)
                pendingActivations++;
            var tile = _lindaSlotTiles[s];
            if ((tf & AtmosSoAFlags.TileModified) != 0)
            {
                var air = tile.Air;
                if (air != null)
                {
                    var mBase = s * AtmosSoAFlags.GasStride;
                    if (!air.Immutable)
                    {
                        buf.Moles.AsSpan(mBase, AtmosSoAFlags.GasStride).CopyTo(air.Moles);
                        air.Temperature = buf.Temp[s];
                    }

                    if (buf.ArchivedCycle[s] == fireCount)
                    {
                        var arch = tile.AirArchived;
                        // As in Archive(), never write into a shared immutable map mixture.
                        if (arch == null || arch.Immutable || ReferenceEquals(arch, air))
                        {
                            arch = new GasMixture(air.Volume);
                            tile.AirArchived = arch;
                        }
                        else
                        {
                            arch.Volume = air.Volume;
                        }
                        buf.ArchivedMoles.AsSpan(mBase, AtmosSoAFlags.GasStride).CopyTo(arch.Moles);
                        arch.Temperature = buf.ArchivedTemp[s];
                        tile.ArchivedCycle = buf.ArchivedCycle[s];
                    }
                }

                tile.CurrentCycle = buf.CurrentCycle[s];
                tile.LastShare = buf.LastShare[s];
            }

            if (!MonstermosEqualization && buf.PressureDir[s] != 0 && buf.PressureDiff[s] != tile.PressureDifference)
            {
                ConsiderPressureDifference(atmosphere, tile, (AtmosDirection)buf.PressureDir[s], buf.PressureDiff[s]);
            }
            else if (!MonstermosEqualization && buf.PressureDir[s] != 0 && !atmosphere.HighPressureDelta.Contains(tile))
            {
                atmosphere.HighPressureDelta.Add(tile);
            }
        }

        var afterScatter = CpuClock.GetTimestamp();
        // 2. Sync excited groups (create new, merge existing, assign tiles, apply cooldown resets).
        if (ExcitedGroups)
        {
            for (var g = initialGroupCount; g < totalGroups; g++)
            {
                if ((buf.GroupFlags[g] & AtmosSoAFlags.GroupMerged) != 0)
                {
                    _lindaSlotGroups[g] = null;
                    continue;
                }
                var root = FindLindaGroupRoot(buf.GroupParent, g);
                if (root == g)
                {
                    var eg = new ExcitedGroup();
                    atmosphere.ExcitedGroups.Add(eg);
                    _lindaSlotGroups[g] = eg;
                }
            }

            for (var g = 0; g < initialGroupCount; g++)
            {
                if ((buf.GroupFlags[g] & AtmosSoAFlags.GroupMerged) == 0)
                    continue;
                var root = FindLindaGroupRoot(buf.GroupParent, g);
                var winGrp = _lindaSlotGroups[root];
                var loseGrp = _lindaSlotGroups[g];
                if (winGrp == null || loseGrp == null || winGrp == loseGrp || loseGrp.Disposed || winGrp.Disposed)
                    continue;
                foreach (var gt in loseGrp.Tiles)
                {
                    gt.ExcitedGroup = winGrp;
                    winGrp.Tiles.Add(gt);
                }
                loseGrp.Tiles.Clear();
                ExcitedGroupDispose(atmosphere, loseGrp);
                ExcitedGroupResetCooldowns(winGrp);
            }

            for (var s = 0; s < tileCount; s++)
            {
                var tile = _lindaSlotTiles[s];
                var gid = buf.GroupId[s];
                if (gid >= 0 && tile.ExcitedGroup == null)
                {
                    var root = FindLindaGroupRoot(buf.GroupParent, gid);
                    var grp = _lindaSlotGroups[root];
                    if (grp != null && !grp.Disposed)
                        ExcitedGroupAddTile(grp, tile);
                }
            }

            for (var g = 0; g < totalGroups; g++)
            {
                if ((buf.GroupFlags[g] & AtmosSoAFlags.GroupMerged) != 0)
                    continue;
                var grp = _lindaSlotGroups[g];
                if (grp == null || grp.Disposed)
                    continue;
                var gf = buf.GroupFlags[g];
                if ((gf & AtmosSoAFlags.GroupResetCooldowns) != 0)
                    ExcitedGroupResetCooldowns(grp);
                else if ((gf & AtmosSoAFlags.GroupResetDismantle) != 0)
                    grp.DismantleCooldown = 0;
            }
        }

        var beforeReplay = CpuClock.GetTimestamp();
        // Replay ProcessCell in queue order. Adding all neighbours up front lets them
        // occupy different free slots in ActiveTiles, changing next cycle's gas exchange.
        for (var s = 0; s < activeCount; s++)
        {
            var tile = _lindaSlotTiles[s];
            var directions = buf.AdjBits[s] >> 4;
            while (directions != 0)
            {
                var d = System.Numerics.BitOperations.TrailingZeroCount((uint) directions);
                directions &= directions - 1;
                var neighbour = buf.AdjSlots[s * 4 + d];
                AddActiveTile(atmosphere, _lindaSlotTiles[neighbour]);
                pendingActivations--;
            }

            if (tile.Air == null)
            {
                RemoveActiveTile(atmosphere, tile);
                continue;
            }

            if ((buf.TileFlags[s] & AtmosSoAFlags.TileNeedsReact) != 0)
                React(tile.Air, tile);

            InvalidateVisuals(ent, tile);

            var remove = true;
            if (tile.Air.Temperature > Atmospherics.MinimumTemperatureStartSuperConduction)
            {
                if (ConsiderSuperconductivity(atmosphere, tile, true))
                    remove = false;
            }

            if (ExcitedGroups && tile.ExcitedGroup == null && remove)
                RemoveActiveTile(atmosphere, tile);
        }

        // Older ABI 1 libraries only report which tiles were activated.
        if (pendingActivations != 0)
        {
            for (var s = 0; s < tileCount; s++)
            {
                if ((buf.TileFlags[s] & AtmosSoAFlags.TileActivated) != 0)
                    AddActiveTile(atmosphere, _lindaSlotTiles[s]);
            }
        }

        BenchCounter.Marks[56] += CpuClock.GetTimestamp() - beforeReplay;
        BenchCounter.Marks[55] += beforeReplay - afterScatter;
        BenchCounter.Marks[54] += afterScatter - beforeScatter;
        return true;
    }

    private void ProcessActiveTilesShadow(
        Entity<GridAtmosphereComponent, GasTileOverlayComponent, MapGridComponent, TransformComponent> ent,
        LindaSoABuffers shadow,
        int tileCount,
        int activeCount,
        int initialGroupCount,
        int maxGroups)
    {
        var fireCount = ent.Comp1.UpdateCounter;
        for (var i = 0; i < activeCount; i++)
            ProcessCell(ent, _lindaSlotTiles[(int)shadow.ActiveSlots[i]], fireCount);

        var args = shadow.BuildArgs(
            tileCount,
            activeCount,
            initialGroupCount,
            maxGroups,
            _reactionCount,
            fireCount,
            MonstermosEqualization,
            ExcitedGroups,
            Superconduction,
            validateIndices: true);
        Array.Fill(shadow.OutCounts, uint.MaxValue);
        var rc = _nativeLindaStep!(ref args);
        if (_readTrap?.Invoke() is > 0 || (rc == 0 && !ValidLindaOutput(shadow, tileCount, activeCount, initialGroupCount, maxGroups)))
            rc = -1;
        if (rc != 0)
        {
            _nativeShadowMismatches++;
            Log.Error($"Atmos LINDA shadow failed with native rc={rc}.");
            return;
        }

        // React runs inline in the baseline. Exclude only connected tiles that could have
        // exchanged gas with a reacting cell. A batch has at most 31 active tiles and 4 neighbours each.
        Span<bool> affected = stackalloc bool[tileCount];
        affected.Clear();
        if (shadow.OutCounts[1] > 0)
        {
            for (var i = 0; i < shadow.OutCounts[1]; i++)
                affected[(int)shadow.OutReactTiles[i]] = true;

            bool changed;
            do
            {
                changed = false;
                for (var slot = 0; slot < activeCount; slot++)
                {
                    for (var d = 0; d < 4; d++)
                    {
                        var neighbor = shadow.AdjSlots[slot * 4 + d];
                        if (neighbor >= tileCount || affected[slot] == affected[(int)neighbor])
                            continue;
                        affected[slot] = affected[(int)neighbor] = true;
                        changed = true;
                    }
                }
            } while (changed);
        }

        var compared = 0;
        var mismatch = false;
        string? detail = null;
        var maxDiff = _nativeShadowMaxDiff;

        void CheckVal(int slot, string field, float expected, float actual, int gas = -1)
        {
            if (expected == actual || (float.IsNaN(expected) && float.IsNaN(actual)))
                return;
            var diff = MathF.Abs(expected - actual);
            if (diff > maxDiff)
                maxDiff = diff;
            var tol = MathF.Max(1e-3f, 1e-4f * MathF.Max(MathF.Abs(expected), MathF.Abs(actual)));
            if ((!float.IsFinite(diff) || diff > tol) && !mismatch)
            {
                mismatch = true;
                if (gas >= 0)
                    field = $"{field}[{gas}]";
                detail = $"LINDA slot[{slot}].{field}: expected={expected:G9}, actual={actual:G9}, diff={diff:G9}";
            }
        }

        for (var s = 0; s < tileCount; s++)
        {
            var tile = _lindaSlotTiles[s];
            var air = tile.Air;
            if (air == null || (shadow.TileFlags[s] & AtmosSoAFlags.TileHasAir) == 0)
                continue;
            if (air.Immutable)
                continue;
            if (affected[s])
            {
                _lindaShadowReactionSkips++;
                continue;
            }
            compared++;
            var mBase = s * AtmosSoAFlags.GasStride;
            for (var g = 0; g < AtmosSoAFlags.GasCount; g++)
                CheckVal(s, "Moles", air.Moles[g], shadow.Moles[mBase + g], g);
            CheckVal(s, "Temp", air.Temperature, shadow.Temp[s]);
            CheckVal(s, "LastShare", tile.LastShare, shadow.LastShare[s]);
        }

        if (compared == 0)
            return;

        _lindaShadowComparedTiles += compared;
        _nativeShadowChecks++;
        _nativeShadowMaxDiff = maxDiff;
        if (mismatch)
        {
            _nativeShadowMismatches++;
            Log.Error($"Atmos LINDA shadow mismatch #{_nativeShadowMismatches}: {detail}");
        }
    }

    private int PackMonstermosZone(
        MonstermosSoABuffers buf,
        TileAtmosphere[] zoneTiles,
        int tc)
    {
        var stamp = NextTilePackStamp();
        for (var i = 0; i < tc; i++)
        {
            var t = zoneTiles[i];
            t.NativeStamp = stamp;
            t.NativeSlot = i;

            var air = t.Air!;
            var mBase = i * AtmosSoAFlags.GasStride;
            air.Moles.AsSpan(0, AtmosSoAFlags.GasStride).CopyTo(buf.Moles.AsSpan(mBase, AtmosSoAFlags.GasStride));
            buf.Temp[i] = air.Temperature;
            buf.Vol[i] = air.Volume;

            byte flags = AtmosSoAFlags.TileHasAir;
            if (air.Immutable)
                flags |= AtmosSoAFlags.TileImmutable;
            if (t.Space)
                flags |= AtmosSoAFlags.TileSpace;
            buf.TileFlags[i] = flags;
            buf.AdjBits[i] = (byte)t.AdjacentBits;
        }

        for (var i = 0; i < tc; i++)
        {
            var t = zoneTiles[i];
            var ab = i * 4;
            for (var d = 0; d < 4; d++)
            {
                var nb = EqualizationNeighbor(t, d);
                buf.AdjSlots[ab + d] = nb != null && nb.NativeStamp == stamp
                    ? (uint)nb.NativeSlot
                    : AtmosSoAFlags.InvalidSlot;
            }
        }

        return stamp;
    }

    private bool ProcessTileEqualizeNative(
        Entity<GridAtmosphereComponent, GasTileOverlayComponent, MapGridComponent, TransformComponent> ent,
        bool useBlood)
    {
        var atmosphere = ent.Comp1;
        if (useBlood && (!EnsureNativeLoaded() || _nativeEqualizeZone == null))
        {
            _nativeFallbacks++;
            return ProcessTileEqualizeBaseline(ent);
        }

        var cycleNum = atmosphere.UpdateCounter;
        var buf = _monstermosBuffers;
        var number = 0;

        while (atmosphere.CurrentRunTiles.TryDequeue(out var tile))
        {
            if (tile.Air != null && tile.MonstermosInfo.LastCycle < cycleNum)
            {
                tile.MonstermosInfo = new MonstermosInfo();
                var startingMoles = tile.Air.TotalMoles;
                var runAtmos = false;

                for (var i = 0; i < Atmospherics.Directions; i++)
                {
                    var direction = (AtmosDirection)(1 << i);
                    if (!tile.AdjacentBits.IsFlagSet(direction))
                        continue;
                    var other = EqualizationNeighbor(tile, i);
                    if (other?.Air == null)
                        continue;
                    if (MathF.Abs(other.Air.TotalMoles - startingMoles) > Atmospherics.MinimumMolesDeltaToMove)
                    {
                        runAtmos = true;
                        break;
                    }
                }

                if (!runAtmos)
                {
                    tile.MonstermosInfo.LastCycle = cycleNum;
                }
                else
                {
                    var queueCycle = ++atmosphere.EqualizationQueueCycleControl;
                    _equalizeTiles[0] = tile;
                    tile.MonstermosInfo.LastQueueCycle = queueCycle;
                    var tileCount = 1;
                    var depressurized = false;

                    for (var i = 0; i < tileCount; i++)
                    {
                        if (i > Atmospherics.MonstermosHardTileLimit)
                            break;
                        var exploring = _equalizeTiles[i]!;

                        for (var j = 0; j < Atmospherics.Directions; j++)
                        {
                            var direction = (AtmosDirection)(1 << j);
                            if (!exploring.AdjacentBits.IsFlagSet(direction))
                                continue;
                            var adj = EqualizationNeighbor(exploring, j);
                            if (adj?.Air == null || adj.MonstermosInfo.LastQueueCycle == queueCycle)
                                continue;
                            adj.MonstermosInfo = new MonstermosInfo { LastQueueCycle = queueCycle };

                            if (tileCount < Atmospherics.MonstermosHardTileLimit)
                                _equalizeTiles[tileCount++] = adj;

                            if (adj.Space && MonstermosDepressurization)
                            {
                                Array.Clear(_equalizeTiles, 0, tileCount);
                                ExplosivelyDepressurize(ent, tile, cycleNum);
                                depressurized = true;
                                break;
                            }
                        }

                        if (depressurized)
                            break;
                    }

                    if (!depressurized)
                    {
                        if (tileCount > Atmospherics.MonstermosTileLimit)
                        {
                            for (var i = Atmospherics.MonstermosTileLimit; i < tileCount; i++)
                            {
                                var otherTile = _equalizeTiles[i];
                                if (otherTile != null)
                                    otherTile.MonstermosInfo.LastQueueCycle = 0;
                            }
                            Array.Clear(_equalizeTiles, Atmospherics.MonstermosTileLimit, tileCount - Atmospherics.MonstermosTileLimit);
                            tileCount = Atmospherics.MonstermosTileLimit;
                        }

                        for (var i = 0; i < tileCount; i++)
                        {
                            var zt = _equalizeTiles[i]!;
                            _monstermosZoneTiles[i] = zt;
                            zt.MonstermosInfo.LastCycle = cycleNum;
                        }
                        Array.Clear(_equalizeTiles, 0, tileCount);

                        PackMonstermosZone(buf, _monstermosZoneTiles, tileCount);

                        if (useBlood)
                        {
                            var args = buf.BuildArgs(tileCount, validateIndices: true);
                            Array.Fill(buf.OutCounts, uint.MaxValue);
                            var rc = _nativeEqualizeZone!(ref args);
                            if (_readTrap?.Invoke() is > 0 || (rc == 0 && !ValidMonstermosOutput(buf, tileCount)))
                                rc = -1;
                            if (rc != 0)
                            {
                                _nativeFallbacks++;
                                if (!_nativeFailureLogged)
                                {
                                    _nativeFailureLogged = true;
                                    Log.Error($"atmos_core_equalize_zone returned {rc}; falling back to C# baseline.");
                                }
                                for (var ri = 0; ri < tileCount; ri++)
                                    _monstermosZoneTiles[ri].MonstermosInfo.LastCycle = cycleNum - 1;
                                return ProcessTileEqualizeBaseline(ent, tile, number);
                            }
                            _nativeMonstermosRuns++;
                        }
                        else
                        {
                            AtmosSoASolver.EqualizeZone(buf, tileCount);
                            _csharpSoAMonstermosRuns++;
                        }

                        for (var i = 0; i < tileCount; i++)
                        {
                            var zt = _monstermosZoneTiles[i];
                            if ((buf.TileFlags[i] & AtmosSoAFlags.TileModified) != 0)
                            {
                                var air = zt.Air!;
                                if (!air.Immutable)
                                {
                                    var mBase = i * AtmosSoAFlags.GasStride;
                                    buf.Moles.AsSpan(mBase, AtmosSoAFlags.GasStride).CopyTo(air.Moles);
                                    air.Temperature = buf.Temp[i];
                                }
                                InvalidateVisuals(ent, zt);
                            }

                            if (buf.PressureDir[i] != 0)
                                ConsiderPressureDifference(atmosphere, zt, (AtmosDirection)buf.PressureDir[i], buf.PressureDiff[i]);
                        }

                        for (var i = 0; i < tileCount; i++)
                        {
                            var otherTile = _monstermosZoneTiles[i];
                            for (var j = 0; j < Atmospherics.Directions; j++)
                            {
                                var direction = (AtmosDirection)(1 << j);
                                if (!otherTile.AdjacentBits.IsFlagSet(direction))
                                    continue;
                                var otherTile2 = EqualizationNeighbor(otherTile, j);
                                if (otherTile2 == null)
                                    continue;
                                if (otherTile2.Air != null && CompareExchange(otherTile2, tile) == GasCompareResult.NoExchange)
                                    continue;
                                AddActiveTile(atmosphere, otherTile2);
                                break;
                            }
                        }
                    }
                }
            }

            if (number++ < LagCheckIterations)
                continue;
            number = 0;
            if (_simulationStopwatch.Elapsed.TotalMilliseconds >= AtmosMaxProcessTime)
                return false;
        }

        return true;
    }

    private bool ProcessTileEqualizeShadow(
        Entity<GridAtmosphereComponent, GasTileOverlayComponent, MapGridComponent, TransformComponent> ent)
    {
        var atmosphere = ent.Comp1;
        if (!EnsureNativeLoaded() || _nativeEqualizeZone == null)
        {
            _nativeFallbacks++;
            return ProcessTileEqualizeBaseline(ent);
        }

        var cycleNum = atmosphere.UpdateCounter;
        var shadow = _shadowMonstermosBuffers;
        var number = 0;
        Span<float> preMolesBuf = stackalloc float[Atmospherics.MonstermosTileLimit];
        Span<float> expGas = stackalloc float[AtmosSoAFlags.GasCount];
        Span<float> actGas = stackalloc float[AtmosSoAFlags.GasCount];

        while (atmosphere.CurrentRunTiles.TryDequeue(out var tile))
        {
            var canShadow = false;
            var tc = 0;
            var didFastSort = false;
            var hasSortTies = false;
            var minPreTemp = Atmospherics.TCMB;
            var maxPreTemp = Atmospherics.TCMB;
            if (tile.Air != null && tile.MonstermosInfo.LastCycle < cycleNum)
            {
                var startMoles = tile.Air.TotalMoles;
                var run = false;
                for (var i = 0; i < Atmospherics.Directions; i++)
                {
                    if (!tile.AdjacentBits.IsFlagSet((AtmosDirection)(1 << i)))
                        continue;
                    var other = EqualizationNeighbor(tile, i);
                    if (other?.Air != null && MathF.Abs(other.Air.TotalMoles - startMoles) > Atmospherics.MinimumMolesDeltaToMove)
                    {
                        run = true;
                        break;
                    }
                }

                if (run)
                {
                    // Snapshot zone topology + pre-state before baseline mutates it.
                    var visited = new HashSet<TileAtmosphere> { tile };
                    var q = new List<TileAtmosphere>(64) { tile };
                    var touchesSpace = false;
                    for (var qi = 0; qi < q.Count; qi++)
                    {
                        if (qi > Atmospherics.MonstermosHardTileLimit)
                            break;
                        var cur = q[qi];
                        for (var j = 0; j < Atmospherics.Directions; j++)
                        {
                            var adj = EqualizationNeighbor(cur, j);
                            if (adj?.Air == null || !visited.Add(adj))
                                continue;
                            if (q.Count < Atmospherics.MonstermosHardTileLimit)
                                q.Add(adj);
                            if (adj.Space && MonstermosDepressurization)
                            {
                                touchesSpace = true;
                                break;
                            }
                        }
                        if (touchesSpace)
                            break;
                    }

                    if (!touchesSpace)
                    {
                        tc = Math.Min(q.Count, Atmospherics.MonstermosTileLimit);
                        for (var i = 0; i < tc; i++)
                            _shadowMonstermosZoneTiles[i] = q[i];
                        PackMonstermosZone(shadow, _shadowMonstermosZoneTiles, tc);

                        // Detect whether the fast-pass unstable sort runs with equal-MoleDelta ties.
                        var preMoles = preMolesBuf[..tc];
                        var sumMoles = 0f;
                        minPreTemp = float.PositiveInfinity;
                        maxPreTemp = float.NegativeInfinity;
                        for (var i = 0; i < tc; i++)
                        {
                            var mBase = i * AtmosSoAFlags.GasStride;
                            var tm = 0f;
                            for (var g = 0; g < AtmosSoAFlags.GasStride; g++)
                                tm += shadow.Moles[mBase + g];
                            preMoles[i] = tm;
                            sumMoles += tm;
                            var pt = shadow.Temp[i];
                            if (pt < minPreTemp)
                                minPreTemp = pt;
                            if (pt > maxPreTemp)
                                maxPreTemp = pt;
                        }
                        var avgMoles = sumMoles / tc;
                        var giverLen = 0;
                        for (var i = 0; i < tc; i++)
                        {
                            if (preMoles[i] > avgMoles)
                                giverLen++;
                        }
                        var takerLen = tc - giverLen;
                        didFastSort = (giverLen >= 31 || (1L << giverLen) > tc)
                                      && (takerLen >= 31 || (1L << takerLen) > tc);
                        if (didFastSort)
                        {
                            preMoles.Sort();
                            for (var k = 1; k < tc; k++)
                            {
                                if (preMoles[k] == preMoles[k - 1])
                                {
                                    hasSortTies = true;
                                    break;
                                }
                            }
                        }

                        canShadow = true;
                    }
                }
            }

            EqualizePressureInZone(ent, tile, cycleNum);

            if (canShadow)
            {
                var args = shadow.BuildArgs(tc, validateIndices: true);
                Array.Fill(shadow.OutCounts, uint.MaxValue);
                var rc = _nativeEqualizeZone!(ref args);
                if (_readTrap?.Invoke() is > 0 || (rc == 0 && !ValidMonstermosOutput(shadow, tc)))
                    rc = -1;
                if (rc != 0)
                {
                    _nativeShadowMismatches++;
                    Log.Error($"Atmos Monstermos shadow failed with native rc={rc}.");
                }
                else
                {
                    _nativeShadowChecks++;
                    var mismatch = false;
                    string? detail = null;
                    var maxDiff = _nativeShadowMaxDiff;
                    if (!didFastSort || !hasSortTies)
                    {
                        for (var i = 0; i < tc; i++)
                        {
                            var zt = _shadowMonstermosZoneTiles[i];
                            var air = zt.Air!;
                            if (air.Immutable)
                                continue;
                            var mBase = i * AtmosSoAFlags.GasStride;
                            for (var g = 0; g < AtmosSoAFlags.GasCount; g++)
                            {
                                var exp = air.Moles[g];
                                var act = shadow.Moles[mBase + g];
                                var diff = MathF.Abs(exp - act);
                                if (diff > maxDiff)
                                    maxDiff = diff;
                                var tol = MathF.Max(1e-3f, 1e-4f * MathF.Max(MathF.Abs(exp), MathF.Abs(act)));
                                if ((!float.IsFinite(diff) || diff > tol) && !mismatch)
                                {
                                    mismatch = true;
                                    detail = $"Monstermos slot[{i}].Moles[{g}]: expected={exp:G9}, actual={act:G9}, diff={diff:G9}";
                                }
                            }
                            {
                                var exp = air.Temperature;
                                var act = shadow.Temp[i];
                                var diff = MathF.Abs(exp - act);
                                if (diff > maxDiff)
                                    maxDiff = diff;
                                var tol = MathF.Max(1e-2f, 1e-4f * MathF.Max(MathF.Abs(exp), MathF.Abs(act)));
                                if ((!float.IsFinite(diff) || diff > tol) && !mismatch)
                                {
                                    mismatch = true;
                                    detail = $"Monstermos slot[{i}].Temp: expected={exp:G9}, actual={act:G9}, diff={diff:G9}";
                                }
                            }
                        }
                    }
                    else
                    {
                        // Array.Sort (IntroSort) and heapsort_by_delta can break equal-MoleDelta ties into different
                        // fast-pass DAGs and FinalizeEq cycle-break points, so tied fast-pass zones verify strict
                        // zone-wide mass/per-gas/energy conservation plus per-tile physical bounds instead of per-tile equality.
                        expGas.Clear();
                        actGas.Clear();
                        var expEnergy = 0f;
                        var actEnergy = 0f;
                        var expTotalZone = 0f;
                        var actTotalZone = 0f;
                        var tMin = MathF.Min(minPreTemp, Atmospherics.TCMB) - 1e-2f;
                        var tMax = MathF.Max(maxPreTemp, Atmospherics.TCMB) + 1e-2f;
                        var gasLimit = Math.Min(AtmosSoAFlags.GasCount, GasSpecificHeats.Length);

                        for (var i = 0; i < tc; i++)
                        {
                            var zt = _shadowMonstermosZoneTiles[i];
                            var air = zt.Air!;
                            if (air.Immutable)
                                continue;
                            var mBase = i * AtmosSoAFlags.GasStride;
                            var expTm = 0f;
                            var actTm = 0f;
                            var expHc = 0f;
                            var actHc = 0f;
                            for (var g = 0; g < AtmosSoAFlags.GasCount; g++)
                            {
                                var em = air.Moles[g];
                                var am = shadow.Moles[mBase + g];
                                if ((!float.IsFinite(am) || am < 0f) && !mismatch)
                                {
                                    mismatch = true;
                                    detail = $"Monstermos(tie) slot[{i}].Moles[{g}] invalid={am:G9}";
                                }
                                expGas[g] += em;
                                actGas[g] += am;
                                expTm += em;
                                actTm += am;
                                if (g < gasLimit)
                                {
                                    expHc += em * GasSpecificHeats[g];
                                    actHc += am * GasSpecificHeats[g];
                                }
                            }
                            for (var g = AtmosSoAFlags.GasCount; g < AtmosSoAFlags.GasStride; g++)
                            {
                                var am = shadow.Moles[mBase + g];
                                if ((!float.IsFinite(am) || am < 0f) && !mismatch)
                                {
                                    mismatch = true;
                                    detail = $"Monstermos(tie) slot[{i}].Moles[{g}] invalid={am:G9}";
                                }
                                expTm += air.Moles[g];
                                actTm += am;
                            }

                            var at = shadow.Temp[i];
                            if ((!float.IsFinite(at) || at < tMin || at > tMax) && !mismatch)
                            {
                                mismatch = true;
                                detail = $"Monstermos(tie) slot[{i}].Temp out-of-range={at:G9}, bounds=[{tMin:G9}, {tMax:G9}]";
                            }

                            expTotalZone += expTm;
                            actTotalZone += actTm;

                            expEnergy += air.Temperature * MathF.Max(expHc, Atmospherics.MinimumHeatCapacity);
                            actEnergy += at * MathF.Max(actHc, Atmospherics.MinimumHeatCapacity);
                        }

                        var zDiff = MathF.Abs(expTotalZone - actTotalZone);
                        if (zDiff > maxDiff)
                            maxDiff = zDiff;
                        var zTol = MathF.Max(1e-2f, 1e-4f * MathF.Max(MathF.Abs(expTotalZone), MathF.Abs(actTotalZone)));
                        if ((!float.IsFinite(zDiff) || zDiff > zTol) && !mismatch)
                        {
                            mismatch = true;
                            detail = $"Monstermos(tie) zone.TotalMoles: expected={expTotalZone:G9}, actual={actTotalZone:G9}, diff={zDiff:G9}";
                        }

                        for (var g = 0; g < AtmosSoAFlags.GasCount; g++)
                        {
                            var gDiff = MathF.Abs(expGas[g] - actGas[g]);
                            if (gDiff > maxDiff)
                                maxDiff = gDiff;
                            var gTol = MathF.Max(1e-2f, 1e-4f * MathF.Max(MathF.Abs(expGas[g]), MathF.Abs(actGas[g])));
                            if ((!float.IsFinite(gDiff) || gDiff > gTol) && !mismatch)
                            {
                                mismatch = true;
                                detail = $"Monstermos(tie) zone.Moles[{g}]: expected={expGas[g]:G9}, actual={actGas[g]:G9}, diff={gDiff:G9}";
                            }
                        }

                        var eDiff = MathF.Abs(expEnergy - actEnergy);
                        var eTol = MathF.Max(1.0f, 1e-3f * MathF.Max(MathF.Abs(expEnergy), MathF.Abs(actEnergy)));
                        if ((!float.IsFinite(eDiff) || eDiff > eTol) && !mismatch)
                        {
                            mismatch = true;
                            detail = $"Monstermos(tie) zone.Energy: expected={expEnergy:G9}, actual={actEnergy:G9}, diff={eDiff:G9}";
                        }
                    }
                    _nativeShadowMaxDiff = maxDiff;
                    if (mismatch)
                    {
                        _nativeShadowMismatches++;
                        Log.Error($"Atmos Monstermos shadow mismatch #{_nativeShadowMismatches}: {detail}");
                    }
                }
            }

            if (number++ < LagCheckIterations)
                continue;
            number = 0;
            if (_simulationStopwatch.Elapsed.TotalMilliseconds >= AtmosMaxProcessTime)
                return false;
        }

        return true;
    }

    private sealed class AtmosDeltaPressureCache
    {
        public int Start;
        public int EntityCount;
        public Entity<DeltaPressureComponent>[] Entities = [];
        public AirtightComponent[] Airtights = [];
        public readonly List<TileAtmosphere> UniqueTiles = new();
        public readonly DeltaPressureSoABuffers Buffers = new();
    }

    private AtmosDeltaPressureCache EnsureDeltaPressureCache(GridAtmosphereComponent atmosphere, int start, int count)
    {
        var list = atmosphere.DeltaPressureEntities;
        if (atmosphere.DeltaPressureCache is not Dictionary<int, AtmosDeltaPressureCache> batches)
        {
            batches = new();
            atmosphere.DeltaPressureCache = batches;
        }

        if (atmosphere.DeltaPressureCacheDirty)
        {
            // Reuse pinned arrays while releasing stale references in all batches.
            foreach (var old in batches.Values)
            {
                Array.Clear(old.Entities, 0, old.EntityCount);
                Array.Clear(old.Airtights, 0, old.EntityCount);
                old.UniqueTiles.Clear();
                old.EntityCount = 0;
            }
            atmosphere.DeltaPressureCacheDirty = false;
        }

        // Removals during a pause can shift the cursor. Keep one set of pinned buffers per batch.
        var batch = start / atmosphere.DeltaPressureCachedBatchSize;
        if (!batches.TryGetValue(batch, out var cache))
            batches[batch] = cache = new AtmosDeltaPressureCache();
        else if (cache.Start == start && cache.EntityCount == count)
            return cache;
        else if (cache.EntityCount > count)
        {
            Array.Clear(cache.Entities, count, cache.EntityCount - count);
            Array.Clear(cache.Airtights, count, cache.EntityCount - count);
        }

        if (cache.Entities.Length < count)
        {
            var cap = AtmosSoAMem.NextCap(cache.Entities.Length, count, 64);
            cache.Entities = new Entity<DeltaPressureComponent>[cap];
            cache.Airtights = new AirtightComponent[cap];
        }

        cache.Buffers.EnsureEntryCapacity(Math.Max(1, count));
        var stamp = NextTilePackStamp();
        // Pirate: keep per-batch storage across topology changes and shifted cursors.
        var uniqueList = cache.UniqueTiles;
        uniqueList.Clear();
        uniqueList.EnsureCapacity(count);

        uint SlotOf(TileAtmosphere? t)
        {
            if (t == null)
                return AtmosSoAFlags.InvalidSlot;
            if (t.NativeStamp == stamp)
                return (uint)t.NativeSlot;
            var s = uniqueList.Count;
            t.NativeStamp = stamp;
            t.NativeSlot = s;
            uniqueList.Add(t);
            return (uint)s;
        }

        var tiles = atmosphere.Tiles;
        var entries = cache.Buffers.Entries;
        for (var i = 0; i < count; i++)
        {
            var ent = list[start + i];
            var airtight = _airtightQuery.Comp(ent);
            cache.Entities[i] = ent;
            cache.Airtights[i] = airtight;

            var pos = airtight.LastPosition.Tile;
            var t0 = SlotOf(tiles.GetValueOrDefault(pos.Offset(AtmosDirection.North)));
            var t1 = SlotOf(tiles.GetValueOrDefault(pos.Offset(AtmosDirection.South)));
            var t2 = SlotOf(tiles.GetValueOrDefault(pos.Offset(AtmosDirection.East)));
            var t3 = SlotOf(tiles.GetValueOrDefault(pos.Offset(AtmosDirection.West)));
            var center = airtight.NoAirWhenFullyAirBlocked
                ? AtmosSoAFlags.InvalidSlot
                : SlotOf(tiles.GetValueOrDefault(pos));

            entries[i] = new RawDeltaPressureEntry
            {
                T0 = t0,
                T1 = t1,
                T2 = t2,
                T3 = t3,
                CenterSlot = center,
                MinPressure = ent.Comp.MinPressure,
                MinPressureDelta = ent.Comp.MinPressureDelta,
                EntityIndex = (uint)i,
                AirBlockedDir = (byte)airtight.AirBlockedDirection,
                NoAirWhenBlocked = airtight.NoAirWhenFullyAirBlocked ? (byte)1 : (byte)0,
                IsTakingDamage = ent.Comp.IsTakingDamage ? (byte)1 : (byte)0,
                Pad = 0,
            };
        }

        cache.Buffers.EnsureTileCapacity(Math.Max(1, cache.UniqueTiles.Count));
        cache.Buffers.IndicesValidated = false;
        cache.Start = start;
        cache.EntityCount = count;
        return cache;
    }

    private static void FillDeltaPressureTiles(AtmosDeltaPressureCache cache)
    {
        var tiles = CollectionsMarshal.AsSpan(cache.UniqueTiles);
        var pressures = cache.Buffers.TilePressures;
        for (var i = 0; i < tiles.Length; i++)
        {
            var air = tiles[i].Air;
            if (air == null || air.Volume <= 0f)
                pressures[i] = 0f;
            else
                pressures[i] = air.TotalMoles * Atmospherics.R * air.Temperature / air.Volume;
        }

        // Sync dynamic IsTakingDamage state (mutated by baseline/shadow or across live mode switches without tile invalidation).
        var entities = cache.Entities;
        var entries = cache.Buffers.Entries;
        var entityCount = cache.EntityCount;
        for (var i = 0; i < entityCount; i++)
            entries[i].IsTakingDamage = entities[i].Comp.IsTakingDamage ? (byte)1 : (byte)0;
    }

    private bool ProcessDeltaPressureNative(GridAtmosphereComponent atmosphere, int start, int count, bool useBlood)
    {
        if (useBlood && (!EnsureNativeLoaded() || _nativeDeltaPressure == null))
        {
            _nativeFallbacks++;
            return false;
        }

        var cache = EnsureDeltaPressureCache(atmosphere, start, count);
        FillDeltaPressureTiles(cache);
        var buf = cache.Buffers;

        if (useBlood)
        {
            var args = buf.BuildArgs(cache.UniqueTiles.Count, count, forceValidate: false);
            buf.OutCount[0] = uint.MaxValue;
            var rc = _nativeDeltaPressure!(ref args);
            if (_readTrap?.Invoke() is > 0 || (rc == 0 && !ValidPressureOutput(buf, count)))
                rc = -1;
            if (rc != 0)
            {
                _nativeFallbacks++;
                if (!_nativeFailureLogged)
                {
                    _nativeFailureLogged = true;
                    Log.Error($"atmos_core_delta_pressure returned {rc}; falling back to C# baseline.");
                }
                return false;
            }
            buf.IndicesValidated = true;
            _nativeDeltaPressureRuns++;
        }
        else
        {
            AtmosSoASolver.DeltaPressure(buf, count);
            _csharpSoADeltaPressureRuns++;
        }

        var outCount = (int)buf.OutCount[0];
        var outCands = buf.OutCandidates;
        var entities = cache.Entities;

        for (var i = 0; i < outCount; i++)
        {
            ref readonly var c = ref outCands[i];
            var idx = (int)c.EntityIndex;
            var dpEnt = entities[idx];
            if (!_random.Prob(dpEnt.Comp.RandomDamageChance))
                continue;

            EnqueueDeltaPressureDamage(dpEnt, atmosphere, c.MaxPressure, c.MaxDelta);
        }

        return true;
    }

    private void ProcessDeltaPressureShadow(GridAtmosphereComponent atmosphere, int start, int count)
    {
        if (!EnsureNativeLoaded() || _nativeDeltaPressure == null)
        {
            _nativeFallbacks++;
            return;
        }

        var cache = EnsureDeltaPressureCache(atmosphere, start, count);
        FillDeltaPressureTiles(cache);
        var buf = cache.Buffers;
        var args = buf.BuildArgs(cache.UniqueTiles.Count, count, forceValidate: true);
        buf.OutCount[0] = uint.MaxValue;
        var rc = _nativeDeltaPressure!(ref args);
        if (_readTrap?.Invoke() is > 0 || (rc == 0 && !ValidPressureOutput(buf, count)))
            rc = -1;
        if (rc != 0)
        {
            _nativeShadowMismatches++;
            Log.Error($"Atmos DeltaPressure shadow failed with native rc={rc}.");
            return;
        }

        _nativeShadowChecks++;
        // Cross-check Blood output against C# scalar baseline formula before baseline mutates damage states.
        var outCount = (int)buf.OutCount[0];
        var outCands = buf.OutCandidates;
        var tiles = atmosphere.Tiles;
        var mismatch = false;
        string? detail = null;
        var maxDiff = _nativeShadowMaxDiff;

        Span<float> p = stackalloc float[4];
        var matched = new bool[count];
        for (var i = 0; i < outCount; i++)
        {
            ref readonly var c = ref outCands[i];
            var idx = (int)c.EntityIndex;
            matched[idx] = true;
            var dpEnt = cache.Entities[idx];
            var airtight = cache.Airtights[idx];
            var pos = airtight.LastPosition.Tile;

            for (var d = 0; d < 4; d++)
            {
                var t = tiles.GetValueOrDefault(pos.Offset((AtmosDirection)(1 << d)));
                p[d] = t?.Air is { Volume: > 0f } mix ? mix.Pressure : 0f;
            }
            if (!airtight.NoAirWhenFullyAirBlocked)
            {
                var cp = tiles.GetValueOrDefault(pos)?.Air?.Pressure ?? 0f;
                for (var d = 0; d < 4; d++)
                {
                    if (!airtight.AirBlockedDirection.HasFlag((AtmosDirection)(1 << d)))
                        p[d] = cp;
                }
            }

            var expMaxP = MathF.Max(MathF.Max(p[0], p[2]), MathF.Max(p[1], p[3]));
            var expMaxD = MathF.Max(MathF.Abs(p[0] - p[1]), MathF.Abs(p[2] - p[3]));
            var dp = MathF.Max(MathF.Abs(expMaxP - c.MaxPressure), MathF.Abs(expMaxD - c.MaxDelta));
            if (dp > maxDiff)
                maxDiff = dp;
            var tol = MathF.Max(1e-2f, 1e-4f * MathF.Max(MathF.Abs(expMaxP), MathF.Abs(expMaxD)));
            if ((!float.IsFinite(dp) || dp > tol) && !mismatch)
            {
                mismatch = true;
                detail = $"DeltaPressure[{idx}]: exp=({expMaxP:G9},{expMaxD:G9}) act=({c.MaxPressure:G9},{c.MaxDelta:G9})";
            }
        }

        // Verify no omitted entity should have fired.
        if (!mismatch)
        {
            for (var i = 0; i < count; i++)
            {
                if (matched[i])
                    continue;
                var dpEnt = cache.Entities[i];
                var airtight = cache.Airtights[i];
                var pos = airtight.LastPosition.Tile;
                for (var d = 0; d < 4; d++)
                {
                    var t = tiles.GetValueOrDefault(pos.Offset((AtmosDirection)(1 << d)));
                    p[d] = t?.Air is { Volume: > 0f } mix ? mix.Pressure : 0f;
                }
                if (!airtight.NoAirWhenFullyAirBlocked)
                {
                    var cp = tiles.GetValueOrDefault(pos)?.Air?.Pressure ?? 0f;
                    for (var d = 0; d < 4; d++)
                    {
                        if (!airtight.AirBlockedDirection.HasFlag((AtmosDirection)(1 << d)))
                            p[d] = cp;
                    }
                }
                var expMaxP = MathF.Max(MathF.Max(p[0], p[2]), MathF.Max(p[1], p[3]));
                var expMaxD = MathF.Max(MathF.Abs(p[0] - p[1]), MathF.Abs(p[2] - p[3]));
                if (expMaxP > dpEnt.Comp.MinPressure || expMaxD > dpEnt.Comp.MinPressureDelta || dpEnt.Comp.IsTakingDamage)
                {
                    mismatch = true;
                    detail = $"DeltaPressure[{i}] omitted by native: exp=({expMaxP:G9},{expMaxD:G9}) min=({dpEnt.Comp.MinPressure:G9},{dpEnt.Comp.MinPressureDelta:G9}) dmg={dpEnt.Comp.IsTakingDamage}";
                    break;
                }
            }
        }

        _nativeShadowMaxDiff = maxDiff;
        if (mismatch)
        {
            _nativeShadowMismatches++;
            Log.Error($"Atmos DeltaPressure shadow mismatch #{_nativeShadowMismatches}: {detail}");
        }
    }
}
