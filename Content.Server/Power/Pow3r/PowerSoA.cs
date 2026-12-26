// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
using System.Runtime.InteropServices;

namespace Content.Server.Power.Pow3r;

internal static class PowerSoAFlags
{
    public const uint TickValidateIndices = 1;

    public const byte LoadEnabled = 1;
    public const byte LoadPaused = 2;
    public const byte LoadAlive = 4;

    public const byte SupplyEnabled = 1;
    public const byte SupplyPaused = 2;
    public const byte SupplyAlive = 4;

    public const byte BatEnabled = 1;
    public const byte BatPaused = 2;
    public const byte BatCanDischarge = 4;
    public const byte BatCanCharge = 8;
    public const byte BatAlive = 16;
    public const byte BatSupMarked = 32;
    public const byte BatLoadMarked = 64;
}

/// <summary>
/// CSR descriptor for a single non-empty network (36 bytes, matches abi.blood RawActiveNet).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RawActiveNet
{
    public uint NetSlot;
    public uint LoadStart;
    public uint LoadLen;
    public uint BatLoadStart;
    public uint BatLoadLen;
    public uint SupStart;
    public uint SupLen;
    public uint BatSupStart;
    public uint BatSupLen;
}

/// <summary>
/// Flat representation of PowerState.Supply (36 bytes, matches abi.blood RawSupply).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RawSupply
{
    public float MaxSupply;
    public float RampRate;
    public float RampTolerance;
    public float RampScaling;
    public float CurrentSupply;
    public float RampTarget;
    public float RampPosition;
    public float AvailableSupply;
    public byte Flags;
    public byte Pad0;
    public byte Pad1;
    public byte Pad2;
}

/// <summary>
/// Flat representation of PowerState.Battery (64 bytes, one cache line, matches abi.blood RawBattery).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RawBattery
{
    public float Capacity;
    public float MaxChargeRate;
    public float MaxSupply;
    public float RampTolerance;
    public float RampRate;
    public float Efficiency;
    public float RampPosition;
    public float CurrentSupply;
    public float CurrentStorage;
    public float CurrentReceiving;
    public float LoadingNetworkDemand;
    public float AvailableSupply;
    public float DesiredPower;
    public float RampTarget;
    public float MaxEffectiveSupply;
    public byte Flags;
    public byte Pad0;
    public byte Pad1;
    public byte Pad2;
}

/// <summary>
/// Flat representation of PowerState.Network aggregate stats (12 bytes, matches abi.blood RawNetworkStats).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RawNetworkStats
{
    public float LastCombinedLoad;
    public float LastCombinedSupply;
    public float LastCombinedMaxSupply;
}

/// <summary>
/// Direct pointer argument block for power_core_tick (208 bytes, matches abi.blood RawPowerTickArgs).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RawPowerTickArgs
{
    public ulong LoadDesiredPtr;
    public ulong LoadReceivingPtr;
    public ulong LoadFlagsPtr;
    public ulong LoadPrevRecvPtr;
    public ulong AliveLoadsPtr;
    public ulong SuppliesPtr;
    public ulong AliveSuppliesPtr;
    public ulong BatteriesPtr;
    public ulong BatPrevSupplyPtr;
    public ulong AliveBatteriesPtr;
    public ulong NetStatsPtr;
    public ulong ActiveNetsPtr;
    public ulong CsrLoadsPtr;
    public ulong CsrBatLoadsPtr;
    public ulong CsrSuppliesPtr;
    public ulong CsrBatSuppliesPtr;
    public ulong OutChangedLoadsPtr;
    public ulong OutChangedBatSupplyPtr;
    public ulong OutCountsPtr;

    public uint LoadCap;
    public uint AliveLoadsCount;
    public uint SupplyCap;
    public uint AliveSuppliesCount;
    public uint BatteryCap;
    public uint AliveBatteriesCount;
    public uint NetCap;
    public uint ActiveNetsCount;
    public uint CsrLoadsLen;
    public uint CsrBatLoadsLen;
    public uint CsrSuppliesLen;
    public uint CsrBatSuppliesLen;
    public float FrameTime;
    public uint Flags;
}

/// <summary>
/// Retained Pinned Object Heap (POH) Structure-of-Arrays storage backing PowerState.
/// Arrays are pinned permanently via GC.AllocateArray(pinned: true), so no unsafe pinning is needed per tick.
/// </summary>
internal sealed class PowerSoA
{
    private const int MinCapacity = 16;

    // Loads
    public float[] LoadDesired;
    public float[] LoadReceiving;
    public byte[] LoadFlags;
    public float[] LoadPrevRecv;
    public uint[] AliveLoads;
    public uint[] OutChangedLoads;
    public bool[] LoadDirtyQueued;
    private List<int> _dirtyLoads = new(64);
    public List<int> ProcessingLoads { get; private set; } = new(64);
    public int AliveLoadsCount;
    public bool AliveLoadsDirty = true;

    public ulong LoadDesiredPtr;
    public ulong LoadReceivingPtr;
    public ulong LoadFlagsPtr;
    public ulong LoadPrevRecvPtr;
    public ulong AliveLoadsPtr;
    public ulong OutChangedLoadsPtr;

    // Supplies
    public RawSupply[] Supplies;
    public uint[] AliveSupplies;
    public int AliveSuppliesCount;
    public bool AliveSuppliesDirty = true;

    public ulong SuppliesPtr;
    public ulong AliveSuppliesPtr;

    // Batteries
    public RawBattery[] Batteries;
    public float[] BatPrevSupply;
    public uint[] AliveBatteries;
    public uint[] OutChangedBatSupply;
    public bool[] BatSupplyDirtyQueued;
    private List<int> _dirtyBatSupply = new(32);
    public List<int> ProcessingBatSupply { get; private set; } = new(32);
    public int AliveBatteriesCount;
    public bool AliveBatteriesDirty = true;

    public ulong BatteriesPtr;
    public ulong BatPrevSupplyPtr;
    public ulong AliveBatteriesPtr;
    public ulong OutChangedBatSupplyPtr;

    // Networks & Active CSR
    public RawNetworkStats[] NetStats;
    public RawActiveNet[] ActiveNets;
    public uint[] CsrLoads;
    public uint[] CsrBatLoads;
    public uint[] CsrSupplies;
    public uint[] CsrBatSupplies;
    public int ActiveNetsCount;
    public int CsrLoadsLen;
    public int CsrBatLoadsLen;
    public int CsrSuppliesLen;
    public int CsrBatSuppliesLen;
    public bool TopologyDirty = true;
    public bool IndicesValidated;

    public ulong NetStatsPtr;
    public ulong ActiveNetsPtr;
    public ulong CsrLoadsPtr;
    public ulong CsrBatLoadsPtr;
    public ulong CsrSuppliesPtr;
    public ulong CsrBatSuppliesPtr;

    // Output counts: [0] = changed loads count, [1] = changed battery supply count.
    public readonly uint[] OutCounts;
    public readonly ulong OutCountsPtr;

    public ShadowBuffers? Shadow;

    public PowerSoA()
    {
        LoadDesired = GC.AllocateArray<float>(MinCapacity, pinned: true);
        LoadReceiving = GC.AllocateArray<float>(MinCapacity, pinned: true);
        LoadFlags = GC.AllocateArray<byte>(MinCapacity, pinned: true);
        LoadPrevRecv = GC.AllocateArray<float>(MinCapacity, pinned: true);
        AliveLoads = GC.AllocateArray<uint>(MinCapacity, pinned: true);
        OutChangedLoads = GC.AllocateArray<uint>(MinCapacity, pinned: true);
        LoadDirtyQueued = new bool[MinCapacity];
        RefreshLoadPtrs();

        Supplies = GC.AllocateArray<RawSupply>(MinCapacity, pinned: true);
        AliveSupplies = GC.AllocateArray<uint>(MinCapacity, pinned: true);
        RefreshSupplyPtrs();

        Batteries = GC.AllocateArray<RawBattery>(MinCapacity, pinned: true);
        BatPrevSupply = GC.AllocateArray<float>(MinCapacity, pinned: true);
        AliveBatteries = GC.AllocateArray<uint>(MinCapacity, pinned: true);
        OutChangedBatSupply = GC.AllocateArray<uint>(MinCapacity, pinned: true);
        BatSupplyDirtyQueued = new bool[MinCapacity];
        RefreshBatteryPtrs();

        NetStats = GC.AllocateArray<RawNetworkStats>(MinCapacity, pinned: true);
        ActiveNets = GC.AllocateArray<RawActiveNet>(MinCapacity, pinned: true);
        CsrLoads = GC.AllocateArray<uint>(MinCapacity, pinned: true);
        CsrBatLoads = GC.AllocateArray<uint>(MinCapacity, pinned: true);
        CsrSupplies = GC.AllocateArray<uint>(MinCapacity, pinned: true);
        CsrBatSupplies = GC.AllocateArray<uint>(MinCapacity, pinned: true);
        RefreshNetPtrs();

        OutCounts = GC.AllocateArray<uint>(2, pinned: true);
        OutCountsPtr = AddrOf(OutCounts);
    }

    private static ulong AddrOf<T>(T[] array) where T : struct
    {
        return (ulong)Marshal.UnsafeAddrOfPinnedArrayElement(array, 0);
    }

    private static int NextCapacity(int current, int needed)
    {
        var cap = Math.Max(current, MinCapacity);
        while (cap < needed)
            cap *= 2;
        return cap;
    }

    private static T[] GrowPinned<T>(T[] current, int needed) where T : struct
    {
        var next = GC.AllocateArray<T>(NextCapacity(current.Length, needed), pinned: true);
        Array.Copy(current, next, current.Length);
        return next;
    }

    private void RefreshLoadPtrs()
    {
        LoadDesiredPtr = AddrOf(LoadDesired);
        LoadReceivingPtr = AddrOf(LoadReceiving);
        LoadFlagsPtr = AddrOf(LoadFlags);
        LoadPrevRecvPtr = AddrOf(LoadPrevRecv);
        AliveLoadsPtr = AddrOf(AliveLoads);
        OutChangedLoadsPtr = AddrOf(OutChangedLoads);
    }

    private void RefreshSupplyPtrs()
    {
        SuppliesPtr = AddrOf(Supplies);
        AliveSuppliesPtr = AddrOf(AliveSupplies);
    }

    private void RefreshBatteryPtrs()
    {
        BatteriesPtr = AddrOf(Batteries);
        BatPrevSupplyPtr = AddrOf(BatPrevSupply);
        AliveBatteriesPtr = AddrOf(AliveBatteries);
        OutChangedBatSupplyPtr = AddrOf(OutChangedBatSupply);
    }

    private void RefreshNetPtrs()
    {
        NetStatsPtr = AddrOf(NetStats);
        ActiveNetsPtr = AddrOf(ActiveNets);
        CsrLoadsPtr = AddrOf(CsrLoads);
        CsrBatLoadsPtr = AddrOf(CsrBatLoads);
        CsrSuppliesPtr = AddrOf(CsrSupplies);
        CsrBatSuppliesPtr = AddrOf(CsrBatSupplies);
    }

    public void EnsureLoadCapacity(int needed)
    {
        if (needed <= LoadDesired.Length)
            return;

        LoadDesired = GrowPinned(LoadDesired, needed);
        LoadReceiving = GrowPinned(LoadReceiving, needed);
        LoadFlags = GrowPinned(LoadFlags, needed);
        LoadPrevRecv = GrowPinned(LoadPrevRecv, needed);
        AliveLoads = GrowPinned(AliveLoads, needed);
        OutChangedLoads = GrowPinned(OutChangedLoads, needed);
        Array.Resize(ref LoadDirtyQueued, LoadDesired.Length);
        RefreshLoadPtrs();
        IndicesValidated = false;
    }

    public void EnsureSupplyCapacity(int needed)
    {
        if (needed <= Supplies.Length)
            return;

        Supplies = GrowPinned(Supplies, needed);
        AliveSupplies = GrowPinned(AliveSupplies, needed);
        RefreshSupplyPtrs();
        IndicesValidated = false;
    }

    public void EnsureBatteryCapacity(int needed)
    {
        if (needed <= Batteries.Length)
            return;

        Batteries = GrowPinned(Batteries, needed);
        BatPrevSupply = GrowPinned(BatPrevSupply, needed);
        AliveBatteries = GrowPinned(AliveBatteries, needed);
        OutChangedBatSupply = GrowPinned(OutChangedBatSupply, needed);
        Array.Resize(ref BatSupplyDirtyQueued, Batteries.Length);
        RefreshBatteryPtrs();
        IndicesValidated = false;
    }

    public void EnsureNetCapacity(int needed)
    {
        if (needed <= NetStats.Length)
            return;

        NetStats = GrowPinned(NetStats, needed);
        NetStatsPtr = AddrOf(NetStats);
        IndicesValidated = false;
    }

    private void EnsureCsrCapacity(int activeNets, int loads, int batLoads, int supplies, int batSupplies)
    {
        var changed = false;
        if (activeNets > ActiveNets.Length)
        {
            ActiveNets = GC.AllocateArray<RawActiveNet>(NextCapacity(ActiveNets.Length, activeNets), pinned: true);
            changed = true;
        }
        if (loads > CsrLoads.Length)
        {
            CsrLoads = GC.AllocateArray<uint>(NextCapacity(CsrLoads.Length, loads), pinned: true);
            changed = true;
        }
        if (batLoads > CsrBatLoads.Length)
        {
            CsrBatLoads = GC.AllocateArray<uint>(NextCapacity(CsrBatLoads.Length, batLoads), pinned: true);
            changed = true;
        }
        if (supplies > CsrSupplies.Length)
        {
            CsrSupplies = GC.AllocateArray<uint>(NextCapacity(CsrSupplies.Length, supplies), pinned: true);
            changed = true;
        }
        if (batSupplies > CsrBatSupplies.Length)
        {
            CsrBatSupplies = GC.AllocateArray<uint>(NextCapacity(CsrBatSupplies.Length, batSupplies), pinned: true);
            changed = true;
        }
        if (changed)
        {
            RefreshNetPtrs();
            IndicesValidated = false;
        }
    }

    public void MarkLoadDirty(int slot)
    {
        if ((uint)slot >= (uint)LoadDirtyQueued.Length || LoadDirtyQueued[slot])
            return;

        LoadDirtyQueued[slot] = true;
        _dirtyLoads.Add(slot);
    }

    public void MarkBatSupplyDirty(int slot)
    {
        if ((uint)slot >= (uint)BatSupplyDirtyQueued.Length || BatSupplyDirtyQueued[slot])
            return;

        BatSupplyDirtyQueued[slot] = true;
        _dirtyBatSupply.Add(slot);
    }

    // Pirate: synchronous power events may dirty a slot again, including the one being dispatched.
    // Detach both queues before the first callback and leave new writes for the following tick.
    public void BeginDirtyPass()
    {
        ProcessingLoads.Clear();
        ProcessingBatSupply.Clear();
        (ProcessingLoads, _dirtyLoads) = (_dirtyLoads, ProcessingLoads);
        (ProcessingBatSupply, _dirtyBatSupply) = (_dirtyBatSupply, ProcessingBatSupply);
        foreach (var slot in ProcessingLoads)
            LoadDirtyQueued[slot] = false;
        foreach (var slot in ProcessingBatSupply)
            BatSupplyDirtyQueued[slot] = false;
    }

    public void MarkAllAliveDirty()
    {
        RebuildAliveListsIfNeeded();
        for (var i = 0; i < AliveLoadsCount; i++)
            MarkLoadDirty((int)AliveLoads[i]);
        for (var i = 0; i < AliveBatteriesCount; i++)
            MarkBatSupplyDirty((int)AliveBatteries[i]);
    }

    public void RebuildAliveListsIfNeeded()
    {
        if (AliveLoadsDirty)
        {
            var count = 0;
            var flags = LoadFlags;
            var alive = AliveLoads;
            for (var i = 0; i < flags.Length; i++)
            {
                if ((flags[i] & PowerSoAFlags.LoadAlive) != 0)
                    alive[count++] = (uint)i;
            }
            AliveLoadsCount = count;
            AliveLoadsDirty = false;
            IndicesValidated = false;
        }

        if (AliveSuppliesDirty)
        {
            var count = 0;
            var supplies = Supplies;
            var alive = AliveSupplies;
            for (var i = 0; i < supplies.Length; i++)
            {
                if ((supplies[i].Flags & PowerSoAFlags.SupplyAlive) != 0)
                    alive[count++] = (uint)i;
            }
            AliveSuppliesCount = count;
            AliveSuppliesDirty = false;
            IndicesValidated = false;
        }

        if (AliveBatteriesDirty)
        {
            var count = 0;
            var bats = Batteries;
            var alive = AliveBatteries;
            for (var i = 0; i < bats.Length; i++)
            {
                if ((bats[i].Flags & PowerSoAFlags.BatAlive) != 0)
                    alive[count++] = (uint)i;
            }
            AliveBatteriesCount = count;
            AliveBatteriesDirty = false;
            IndicesValidated = false;
        }
    }

    public void RebuildTopologyIfNeeded(List<List<PowerState.Network>> groupedNets)
    {
        if (!TopologyDirty)
            return;

        var activeNets = 0;
        var totalLoads = 0;
        var totalBatLoads = 0;
        var totalSups = 0;
        var totalBatSups = 0;

        for (var g = 0; g < groupedNets.Count; g++)
        {
            var layer = groupedNets[g];
            for (var i = 0; i < layer.Count; i++)
            {
                var net = layer[i];
                if (net.Loads.Count == 0 && net.Supplies.Count == 0 && net.BatteryLoads.Count == 0 && net.BatterySupplies.Count == 0)
                {
                    if ((uint)net.Id.Index < (uint)NetStats.Length)
                        NetStats[net.Id.Index] = default;
                    continue;
                }

                activeNets++;
                totalLoads += net.Loads.Count;
                totalBatLoads += net.BatteryLoads.Count;
                totalSups += net.Supplies.Count;
                totalBatSups += net.BatterySupplies.Count;
            }
        }

        EnsureCsrCapacity(activeNets, totalLoads, totalBatLoads, totalSups, totalBatSups);

        var nIdx = 0;
        var lIdx = 0;
        var blIdx = 0;
        var sIdx = 0;
        var bsIdx = 0;

        for (var g = 0; g < groupedNets.Count; g++)
        {
            var layer = groupedNets[g];
            for (var i = 0; i < layer.Count; i++)
            {
                var net = layer[i];
                if (net.Loads.Count == 0 && net.Supplies.Count == 0 && net.BatteryLoads.Count == 0 && net.BatterySupplies.Count == 0)
                    continue;

                var desc = new RawActiveNet
                {
                    NetSlot = (uint)net.Id.Index,
                    LoadStart = (uint)lIdx,
                    LoadLen = (uint)net.Loads.Count,
                    BatLoadStart = (uint)blIdx,
                    BatLoadLen = (uint)net.BatteryLoads.Count,
                    SupStart = (uint)sIdx,
                    SupLen = (uint)net.Supplies.Count,
                    BatSupStart = (uint)bsIdx,
                    BatSupLen = (uint)net.BatterySupplies.Count,
                };
                ActiveNets[nIdx++] = desc;

                for (var j = 0; j < net.Loads.Count; j++)
                    CsrLoads[lIdx++] = (uint)net.Loads[j].Index;
                for (var j = 0; j < net.BatteryLoads.Count; j++)
                    CsrBatLoads[blIdx++] = (uint)net.BatteryLoads[j].Index;
                for (var j = 0; j < net.Supplies.Count; j++)
                    CsrSupplies[sIdx++] = (uint)net.Supplies[j].Index;
                for (var j = 0; j < net.BatterySupplies.Count; j++)
                    CsrBatSupplies[bsIdx++] = (uint)net.BatterySupplies[j].Index;
            }
        }

        ActiveNetsCount = nIdx;
        CsrLoadsLen = lIdx;
        CsrBatLoadsLen = blIdx;
        CsrSuppliesLen = sIdx;
        CsrBatSuppliesLen = bsIdx;
        TopologyDirty = false;
        IndicesValidated = false;
    }

    public RawPowerTickArgs BuildTickArgs(float frameTime, bool forceValidate = false)
    {
        return new RawPowerTickArgs
        {
            LoadDesiredPtr = LoadDesiredPtr,
            LoadReceivingPtr = LoadReceivingPtr,
            LoadFlagsPtr = LoadFlagsPtr,
            LoadPrevRecvPtr = LoadPrevRecvPtr,
            AliveLoadsPtr = AliveLoadsPtr,
            SuppliesPtr = SuppliesPtr,
            AliveSuppliesPtr = AliveSuppliesPtr,
            BatteriesPtr = BatteriesPtr,
            BatPrevSupplyPtr = BatPrevSupplyPtr,
            AliveBatteriesPtr = AliveBatteriesPtr,
            NetStatsPtr = NetStatsPtr,
            ActiveNetsPtr = ActiveNetsPtr,
            CsrLoadsPtr = CsrLoadsPtr,
            CsrBatLoadsPtr = CsrBatLoadsPtr,
            CsrSuppliesPtr = CsrSuppliesPtr,
            CsrBatSuppliesPtr = CsrBatSuppliesPtr,
            OutChangedLoadsPtr = OutChangedLoadsPtr,
            OutChangedBatSupplyPtr = OutChangedBatSupplyPtr,
            OutCountsPtr = OutCountsPtr,
            LoadCap = (uint)LoadDesired.Length,
            AliveLoadsCount = (uint)AliveLoadsCount,
            SupplyCap = (uint)Supplies.Length,
            AliveSuppliesCount = (uint)AliveSuppliesCount,
            BatteryCap = (uint)Batteries.Length,
            AliveBatteriesCount = (uint)AliveBatteriesCount,
            NetCap = (uint)NetStats.Length,
            ActiveNetsCount = (uint)ActiveNetsCount,
            CsrLoadsLen = (uint)CsrLoadsLen,
            CsrBatLoadsLen = (uint)CsrBatLoadsLen,
            CsrSuppliesLen = (uint)CsrSuppliesLen,
            CsrBatSuppliesLen = (uint)CsrBatSuppliesLen,
            FrameTime = frameTime,
            Flags = forceValidate || !IndicesValidated ? PowerSoAFlags.TickValidateIndices : 0u,
        };
    }

    public ShadowBuffers GetOrCreateShadowBuffers()
    {
        Shadow ??= new ShadowBuffers(this);
        Shadow.EnsureMatches(this);
        return Shadow;
    }

    internal sealed class ShadowBuffers
    {
        public float[] LoadReceiving;
        public float[] LoadPrevRecv;
        public RawSupply[] Supplies;
        public RawBattery[] Batteries;
        public float[] BatPrevSupply;
        public RawNetworkStats[] NetStats;
        public uint[] OutChangedLoads;
        public uint[] OutChangedBatSupply;
        public readonly uint[] OutCounts;

        public ulong LoadReceivingPtr;
        public ulong LoadPrevRecvPtr;
        public ulong SuppliesPtr;
        public ulong BatteriesPtr;
        public ulong BatPrevSupplyPtr;
        public ulong NetStatsPtr;
        public ulong OutChangedLoadsPtr;
        public ulong OutChangedBatSupplyPtr;
        public readonly ulong OutCountsPtr;

        public ShadowBuffers(PowerSoA src)
        {
            LoadReceiving = GC.AllocateArray<float>(src.LoadReceiving.Length, pinned: true);
            LoadPrevRecv = GC.AllocateArray<float>(src.LoadPrevRecv.Length, pinned: true);
            Supplies = GC.AllocateArray<RawSupply>(src.Supplies.Length, pinned: true);
            Batteries = GC.AllocateArray<RawBattery>(src.Batteries.Length, pinned: true);
            BatPrevSupply = GC.AllocateArray<float>(src.BatPrevSupply.Length, pinned: true);
            NetStats = GC.AllocateArray<RawNetworkStats>(src.NetStats.Length, pinned: true);
            OutChangedLoads = GC.AllocateArray<uint>(src.OutChangedLoads.Length, pinned: true);
            OutChangedBatSupply = GC.AllocateArray<uint>(src.OutChangedBatSupply.Length, pinned: true);
            OutCounts = GC.AllocateArray<uint>(2, pinned: true);
            OutCountsPtr = AddrOf(OutCounts);
            RefreshPtrs();
        }

        private void RefreshPtrs()
        {
            LoadReceivingPtr = AddrOf(LoadReceiving);
            LoadPrevRecvPtr = AddrOf(LoadPrevRecv);
            SuppliesPtr = AddrOf(Supplies);
            BatteriesPtr = AddrOf(Batteries);
            BatPrevSupplyPtr = AddrOf(BatPrevSupply);
            NetStatsPtr = AddrOf(NetStats);
            OutChangedLoadsPtr = AddrOf(OutChangedLoads);
            OutChangedBatSupplyPtr = AddrOf(OutChangedBatSupply);
        }

        public void EnsureMatches(PowerSoA src)
        {
            var changed = false;
            if (LoadReceiving.Length != src.LoadReceiving.Length)
            {
                LoadReceiving = GC.AllocateArray<float>(src.LoadReceiving.Length, pinned: true);
                LoadPrevRecv = GC.AllocateArray<float>(src.LoadPrevRecv.Length, pinned: true);
                OutChangedLoads = GC.AllocateArray<uint>(src.OutChangedLoads.Length, pinned: true);
                changed = true;
            }
            if (Supplies.Length != src.Supplies.Length)
            {
                Supplies = GC.AllocateArray<RawSupply>(src.Supplies.Length, pinned: true);
                changed = true;
            }
            if (Batteries.Length != src.Batteries.Length)
            {
                Batteries = GC.AllocateArray<RawBattery>(src.Batteries.Length, pinned: true);
                BatPrevSupply = GC.AllocateArray<float>(src.BatPrevSupply.Length, pinned: true);
                OutChangedBatSupply = GC.AllocateArray<uint>(src.OutChangedBatSupply.Length, pinned: true);
                changed = true;
            }
            if (NetStats.Length != src.NetStats.Length)
            {
                NetStats = GC.AllocateArray<RawNetworkStats>(src.NetStats.Length, pinned: true);
                changed = true;
            }
            if (changed)
                RefreshPtrs();
        }

        public void CopyFrom(PowerSoA src)
        {
            Array.Copy(src.LoadReceiving, LoadReceiving, src.LoadReceiving.Length);
            Array.Copy(src.LoadPrevRecv, LoadPrevRecv, src.LoadPrevRecv.Length);
            Array.Copy(src.Supplies, Supplies, src.Supplies.Length);
            Array.Copy(src.Batteries, Batteries, src.Batteries.Length);
            Array.Copy(src.BatPrevSupply, BatPrevSupply, src.BatPrevSupply.Length);
            Array.Copy(src.NetStats, NetStats, src.NetStats.Length);
            OutCounts[0] = 0;
            OutCounts[1] = 0;
        }

        public void RestoreAfterFailure(PowerSoA target)
        {
            Array.Copy(LoadReceiving, target.LoadReceiving, target.LoadReceiving.Length);
            Array.Copy(LoadPrevRecv, target.LoadPrevRecv, target.LoadPrevRecv.Length);
            Array.Copy(Supplies, target.Supplies, target.Supplies.Length);
            Array.Copy(Batteries, target.Batteries, target.Batteries.Length);
            Array.Copy(BatPrevSupply, target.BatPrevSupply, target.BatPrevSupply.Length);
            Array.Copy(NetStats, target.NetStats, target.NetStats.Length);
            Array.Clear(target.OutCounts);
            target.IndicesValidated = false;
        }

        public RawPowerTickArgs BuildTickArgs(PowerSoA src, float frameTime, bool forceValidate = false)
        {
            var args = src.BuildTickArgs(frameTime, forceValidate);
            args.LoadReceivingPtr = LoadReceivingPtr;
            args.LoadPrevRecvPtr = LoadPrevRecvPtr;
            args.SuppliesPtr = SuppliesPtr;
            args.BatteriesPtr = BatteriesPtr;
            args.BatPrevSupplyPtr = BatPrevSupplyPtr;
            args.NetStatsPtr = NetStatsPtr;
            args.OutChangedLoadsPtr = OutChangedLoadsPtr;
            args.OutChangedBatSupplyPtr = OutChangedBatSupplyPtr;
            args.OutCountsPtr = OutCountsPtr;
            return args;
        }
    }
}
