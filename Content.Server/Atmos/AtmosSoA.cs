// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
using System.Runtime.InteropServices;

namespace Content.Server.Atmos;

internal static class AtmosSoAFlags
{
    public const int GasCount = 14;
    public const int GasStride = 16;
    public const uint TickValidateIndices = 1;
    // LINDA returns the directions it activated in the upper four bits of each adjacency byte.
    public const uint TickLindaActivations = 2;
    public const uint InvalidSlot = 0xFFFFFFFFu;

    // Tile flags (u8)
    public const byte TileHasAir = 1;
    public const byte TileImmutable = 2;
    public const byte TileSpace = 4;
    public const byte TileExcited = 8;
    public const byte TileModified = 16;
    public const byte TileNeedsReact = 32;
    public const byte TileActivated = 64;
    public const byte TileDeactivated = 128;

    // Excited group flags (u8)
    public const byte GroupResetCooldowns = 1;
    public const byte GroupResetDismantle = 2;
    public const byte GroupMerged = 4;
}

/// <summary>One DeltaPressure entity entry (36 bytes, matches abi.blood).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RawDeltaPressureEntry
{
    public uint T0;
    public uint T1;
    public uint T2;
    public uint T3;
    public uint CenterSlot;
    public float MinPressure;
    public float MinPressureDelta;
    public uint EntityIndex;
    public byte AirBlockedDir;
    public byte NoAirWhenBlocked;
    public byte IsTakingDamage;
    public byte Pad;
}

/// <summary>Output candidate from atmos_core_delta_pressure (12 bytes, matches abi.blood).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RawDeltaPressureOut
{
    public uint EntityIndex;
    public float MaxPressure;
    public float MaxDelta;
}

/// <summary>Argument block for atmos_core_delta_pressure (48 bytes, matches abi.blood).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RawDeltaPressureArgs
{
    public ulong TilePressuresPtr;
    public ulong EntriesPtr;
    public ulong OutCandidatesPtr;
    public ulong OutCountPtr;
    public uint TileCount;
    public uint EntryCount;
    public uint OutCap;
    public uint Flags;
}

/// <summary>Dynamic reaction pre-filter header (16 bytes, matches abi.blood).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RawReactionHeader
{
    public float MinTemp;
    public float MaxTemp;
    public float MinEnergy;
    public uint Pad;
}

/// <summary>Argument block for atmos_core_linda_step (216 bytes, matches abi.blood).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RawLindaArgs
{
    public ulong MolesPtr;
    public ulong ArchivedMolesPtr;
    public ulong TempPtr;
    public ulong ArchivedTempPtr;
    public ulong VolPtr;
    public ulong TileFlagsPtr;
    public ulong AdjBitsPtr;
    public ulong AdjSlotsPtr;
    public ulong CurrentCyclePtr;
    public ulong ArchivedCyclePtr;
    public ulong LastSharePtr;
    public ulong GroupIdPtr;
    public ulong GroupParentPtr;
    public ulong GroupSizePtr;
    public ulong GroupFlagsPtr;
    public ulong PressureDiffPtr;
    public ulong PressureDirPtr;
    public ulong SpecificHeatsPtr;
    public ulong ReactionsPtr;
    public ulong ReactionMinReqsPtr;
    public ulong OutReactTilesPtr;
    public ulong OutCountsPtr;
    public ulong ActiveSlotsPtr;

    public uint TileCount;
    public uint ActiveCount;
    public uint GroupCount;
    public uint MaxGroups;
    public uint ReactionCount;
    public int FireCount;
    public byte MonstermosEq;
    public byte ExcitedGroups;
    public byte Superconduction;
    public byte Pad0;
    public uint Flags;
}

/// <summary>Argument block for atmos_core_equalize_zone (168 bytes, matches abi.blood).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RawMonstermosArgs
{
    public ulong MolesPtr;
    public ulong TempPtr;
    public ulong VolPtr;
    public ulong TileFlagsPtr;
    public ulong AdjBitsPtr;
    public ulong AdjSlotsPtr;
    public ulong SpecificHeatsPtr;
    public ulong MoleDeltaPtr;
    public ulong TransferDirsPtr;
    public ulong FastDonePtr;
    public ulong SlowCyclePtr;
    public ulong CurDirPtr;
    public ulong CurAmtPtr;
    public ulong GiverBufPtr;
    public ulong TakerBufPtr;
    public ulong QueueBufPtr;
    public ulong SortIdxPtr;
    public ulong PressureDiffPtr;
    public ulong PressureDirPtr;
    public ulong OutCountsPtr;

    public uint TileCount;
    public uint Flags;
}

internal static class AtmosSoAMem
{
    public static ulong AddrOf<T>(T[] array) where T : struct
    {
        return (ulong)Marshal.UnsafeAddrOfPinnedArrayElement(array, 0);
    }

    public static int NextCap(int current, int needed, int minCap = 16)
    {
        var cap = Math.Max(current, minCap);
        while (cap < needed)
            cap *= 2;
        return cap;
    }
}

/// <summary>POH-pinned buffers for atmos_core_delta_pressure.</summary>
internal sealed class DeltaPressureSoABuffers
{
    public float[] TilePressures;
    public RawDeltaPressureEntry[] Entries;
    public RawDeltaPressureOut[] OutCandidates;
    public readonly uint[] OutCount;

    public ulong TilePressuresPtr;
    public ulong EntriesPtr;
    public ulong OutCandidatesPtr;
    public readonly ulong OutCountPtr;

    public bool IndicesValidated;

    public DeltaPressureSoABuffers(int initTiles = 256, int initEntries = 256)
    {
        TilePressures = GC.AllocateArray<float>(initTiles, pinned: true);
        Entries = GC.AllocateArray<RawDeltaPressureEntry>(initEntries, pinned: true);
        OutCandidates = GC.AllocateArray<RawDeltaPressureOut>(initEntries, pinned: true);
        OutCount = GC.AllocateArray<uint>(1, pinned: true);
        TilePressuresPtr = AtmosSoAMem.AddrOf(TilePressures);
        EntriesPtr = AtmosSoAMem.AddrOf(Entries);
        OutCandidatesPtr = AtmosSoAMem.AddrOf(OutCandidates);
        OutCountPtr = AtmosSoAMem.AddrOf(OutCount);
    }

    public void EnsureTileCapacity(int needed)
    {
        if (needed <= TilePressures.Length)
            return;
        TilePressures = GC.AllocateArray<float>(AtmosSoAMem.NextCap(TilePressures.Length, needed, 256), pinned: true);
        TilePressuresPtr = AtmosSoAMem.AddrOf(TilePressures);
        IndicesValidated = false;
    }

    public void EnsureEntryCapacity(int needed)
    {
        if (needed <= Entries.Length)
            return;
        var cap = AtmosSoAMem.NextCap(Entries.Length, needed, 256);
        Entries = GC.AllocateArray<RawDeltaPressureEntry>(cap, pinned: true);
        OutCandidates = GC.AllocateArray<RawDeltaPressureOut>(cap, pinned: true);
        EntriesPtr = AtmosSoAMem.AddrOf(Entries);
        OutCandidatesPtr = AtmosSoAMem.AddrOf(OutCandidates);
        IndicesValidated = false;
    }

    public RawDeltaPressureArgs BuildArgs(int tileCount, int entryCount, bool forceValidate = false)
    {
        return new RawDeltaPressureArgs
        {
            TilePressuresPtr = TilePressuresPtr,
            EntriesPtr = EntriesPtr,
            OutCandidatesPtr = OutCandidatesPtr,
            OutCountPtr = OutCountPtr,
            TileCount = (uint)tileCount,
            EntryCount = (uint)entryCount,
            OutCap = (uint)OutCandidates.Length,
            Flags = forceValidate || !IndicesValidated ? AtmosSoAFlags.TickValidateIndices : 0u,
        };
    }
}

/// <summary>POH-pinned buffers for atmos_core_linda_step.</summary>
internal sealed class LindaSoABuffers
{
    public float[] Moles;
    public float[] ArchivedMoles;
    public float[] Temp;
    public float[] ArchivedTemp;
    public float[] Vol;
    public byte[] TileFlags;
    public byte[] AdjBits;
    public uint[] AdjSlots;
    public int[] CurrentCycle;
    public int[] ArchivedCycle;
    public float[] LastShare;
    public int[] GroupId;
    public float[] PressureDiff;
    public byte[] PressureDir;
    public uint[] OutReactTiles;
    public uint[] ActiveSlots;

    public int[] GroupParent;
    public int[] GroupSize;
    public byte[] GroupFlags;

    public float[] SpecificHeats;
    public RawReactionHeader[] Reactions;
    public float[] ReactionMinReqs;
    public readonly uint[] OutCounts;

    public ulong MolesPtr;
    public ulong ArchivedMolesPtr;
    public ulong TempPtr;
    public ulong ArchivedTempPtr;
    public ulong VolPtr;
    public ulong TileFlagsPtr;
    public ulong AdjBitsPtr;
    public ulong AdjSlotsPtr;
    public ulong CurrentCyclePtr;
    public ulong ArchivedCyclePtr;
    public ulong LastSharePtr;
    public ulong GroupIdPtr;
    public ulong PressureDiffPtr;
    public ulong PressureDirPtr;
    public ulong OutReactTilesPtr;
    public ulong ActiveSlotsPtr;
    public ulong GroupParentPtr;
    public ulong GroupSizePtr;
    public ulong GroupFlagsPtr;
    public ulong SpecificHeatsPtr;
    public ulong ReactionsPtr;
    public ulong ReactionMinReqsPtr;
    public readonly ulong OutCountsPtr;

    public LindaSoABuffers(int initTiles = 256, int initGroups = 64)
    {
        Moles = GC.AllocateArray<float>(initTiles * AtmosSoAFlags.GasStride, pinned: true);
        ArchivedMoles = GC.AllocateArray<float>(initTiles * AtmosSoAFlags.GasStride, pinned: true);
        Temp = GC.AllocateArray<float>(initTiles, pinned: true);
        ArchivedTemp = GC.AllocateArray<float>(initTiles, pinned: true);
        Vol = GC.AllocateArray<float>(initTiles, pinned: true);
        TileFlags = GC.AllocateArray<byte>(initTiles, pinned: true);
        AdjBits = GC.AllocateArray<byte>(initTiles, pinned: true);
        AdjSlots = GC.AllocateArray<uint>(initTiles * 4, pinned: true);
        CurrentCycle = GC.AllocateArray<int>(initTiles, pinned: true);
        ArchivedCycle = GC.AllocateArray<int>(initTiles, pinned: true);
        LastShare = GC.AllocateArray<float>(initTiles, pinned: true);
        GroupId = GC.AllocateArray<int>(initTiles, pinned: true);
        PressureDiff = GC.AllocateArray<float>(initTiles, pinned: true);
        PressureDir = GC.AllocateArray<byte>(initTiles, pinned: true);
        OutReactTiles = GC.AllocateArray<uint>(initTiles, pinned: true);
        ActiveSlots = GC.AllocateArray<uint>(initTiles, pinned: true);
        RefreshTilePtrs();

        GroupParent = GC.AllocateArray<int>(initGroups, pinned: true);
        GroupSize = GC.AllocateArray<int>(initGroups, pinned: true);
        GroupFlags = GC.AllocateArray<byte>(initGroups, pinned: true);
        RefreshGroupPtrs();

        SpecificHeats = GC.AllocateArray<float>(AtmosSoAFlags.GasStride, pinned: true);
        SpecificHeatsPtr = AtmosSoAMem.AddrOf(SpecificHeats);

        Reactions = GC.AllocateArray<RawReactionHeader>(16, pinned: true);
        ReactionMinReqs = GC.AllocateArray<float>(16 * AtmosSoAFlags.GasStride, pinned: true);
        ReactionsPtr = AtmosSoAMem.AddrOf(Reactions);
        ReactionMinReqsPtr = AtmosSoAMem.AddrOf(ReactionMinReqs);

        OutCounts = GC.AllocateArray<uint>(4, pinned: true);
        OutCountsPtr = AtmosSoAMem.AddrOf(OutCounts);
    }

    private void RefreshTilePtrs()
    {
        MolesPtr = AtmosSoAMem.AddrOf(Moles);
        ArchivedMolesPtr = AtmosSoAMem.AddrOf(ArchivedMoles);
        TempPtr = AtmosSoAMem.AddrOf(Temp);
        ArchivedTempPtr = AtmosSoAMem.AddrOf(ArchivedTemp);
        VolPtr = AtmosSoAMem.AddrOf(Vol);
        TileFlagsPtr = AtmosSoAMem.AddrOf(TileFlags);
        AdjBitsPtr = AtmosSoAMem.AddrOf(AdjBits);
        AdjSlotsPtr = AtmosSoAMem.AddrOf(AdjSlots);
        CurrentCyclePtr = AtmosSoAMem.AddrOf(CurrentCycle);
        ArchivedCyclePtr = AtmosSoAMem.AddrOf(ArchivedCycle);
        LastSharePtr = AtmosSoAMem.AddrOf(LastShare);
        GroupIdPtr = AtmosSoAMem.AddrOf(GroupId);
        PressureDiffPtr = AtmosSoAMem.AddrOf(PressureDiff);
        PressureDirPtr = AtmosSoAMem.AddrOf(PressureDir);
        OutReactTilesPtr = AtmosSoAMem.AddrOf(OutReactTiles);
        ActiveSlotsPtr = AtmosSoAMem.AddrOf(ActiveSlots);
    }

    private void RefreshGroupPtrs()
    {
        GroupParentPtr = AtmosSoAMem.AddrOf(GroupParent);
        GroupSizePtr = AtmosSoAMem.AddrOf(GroupSize);
        GroupFlagsPtr = AtmosSoAMem.AddrOf(GroupFlags);
    }

    public void EnsureTileCapacity(int needed)
    {
        if (needed <= Temp.Length)
            return;
        var cap = AtmosSoAMem.NextCap(Temp.Length, needed, 256);
        Moles = GC.AllocateArray<float>(cap * AtmosSoAFlags.GasStride, pinned: true);
        ArchivedMoles = GC.AllocateArray<float>(cap * AtmosSoAFlags.GasStride, pinned: true);
        Temp = GC.AllocateArray<float>(cap, pinned: true);
        ArchivedTemp = GC.AllocateArray<float>(cap, pinned: true);
        Vol = GC.AllocateArray<float>(cap, pinned: true);
        TileFlags = GC.AllocateArray<byte>(cap, pinned: true);
        AdjBits = GC.AllocateArray<byte>(cap, pinned: true);
        AdjSlots = GC.AllocateArray<uint>(cap * 4, pinned: true);
        CurrentCycle = GC.AllocateArray<int>(cap, pinned: true);
        ArchivedCycle = GC.AllocateArray<int>(cap, pinned: true);
        LastShare = GC.AllocateArray<float>(cap, pinned: true);
        GroupId = GC.AllocateArray<int>(cap, pinned: true);
        PressureDiff = GC.AllocateArray<float>(cap, pinned: true);
        PressureDir = GC.AllocateArray<byte>(cap, pinned: true);
        OutReactTiles = GC.AllocateArray<uint>(cap, pinned: true);
        ActiveSlots = GC.AllocateArray<uint>(cap, pinned: true);
        RefreshTilePtrs();
    }

    public void EnsureGroupCapacity(int needed)
    {
        if (needed <= GroupParent.Length)
            return;
        var cap = AtmosSoAMem.NextCap(GroupParent.Length, needed, 64);
        GroupParent = GC.AllocateArray<int>(cap, pinned: true);
        GroupSize = GC.AllocateArray<int>(cap, pinned: true);
        GroupFlags = GC.AllocateArray<byte>(cap, pinned: true);
        RefreshGroupPtrs();
    }

    public void EnsureReactionCapacity(int needed)
    {
        if (needed <= Reactions.Length)
            return;
        var cap = AtmosSoAMem.NextCap(Reactions.Length, needed, 16);
        Reactions = GC.AllocateArray<RawReactionHeader>(cap, pinned: true);
        ReactionMinReqs = GC.AllocateArray<float>(cap * AtmosSoAFlags.GasStride, pinned: true);
        ReactionsPtr = AtmosSoAMem.AddrOf(Reactions);
        ReactionMinReqsPtr = AtmosSoAMem.AddrOf(ReactionMinReqs);
    }

    public RawLindaArgs BuildArgs(
        int tileCount,
        int activeCount,
        int groupCount,
        int maxGroups,
        int reactionCount,
        int fireCount,
        bool monstermosEq,
        bool excitedGroups,
        bool superconduction,
        bool validateIndices)
    {
        return new RawLindaArgs
        {
            MolesPtr = MolesPtr,
            ArchivedMolesPtr = ArchivedMolesPtr,
            TempPtr = TempPtr,
            ArchivedTempPtr = ArchivedTempPtr,
            VolPtr = VolPtr,
            TileFlagsPtr = TileFlagsPtr,
            AdjBitsPtr = AdjBitsPtr,
            AdjSlotsPtr = AdjSlotsPtr,
            CurrentCyclePtr = CurrentCyclePtr,
            ArchivedCyclePtr = ArchivedCyclePtr,
            LastSharePtr = LastSharePtr,
            GroupIdPtr = GroupIdPtr,
            GroupParentPtr = GroupParentPtr,
            GroupSizePtr = GroupSizePtr,
            GroupFlagsPtr = GroupFlagsPtr,
            PressureDiffPtr = PressureDiffPtr,
            PressureDirPtr = PressureDirPtr,
            SpecificHeatsPtr = SpecificHeatsPtr,
            ReactionsPtr = ReactionsPtr,
            ReactionMinReqsPtr = ReactionMinReqsPtr,
            OutReactTilesPtr = OutReactTilesPtr,
            OutCountsPtr = OutCountsPtr,
            ActiveSlotsPtr = ActiveSlotsPtr,
            TileCount = (uint)tileCount,
            ActiveCount = (uint)activeCount,
            GroupCount = (uint)groupCount,
            MaxGroups = (uint)maxGroups,
            ReactionCount = (uint)reactionCount,
            FireCount = fireCount,
            MonstermosEq = monstermosEq ? (byte)1 : (byte)0,
            ExcitedGroups = excitedGroups ? (byte)1 : (byte)0,
            Superconduction = superconduction ? (byte)1 : (byte)0,
            Pad0 = 0,
            Flags = validateIndices ? AtmosSoAFlags.TickValidateIndices : 0u,
        };
    }
}

/// <summary>POH-pinned buffers for atmos_core_equalize_zone (max 200 tiles).</summary>
internal sealed class MonstermosSoABuffers
{
    public const int MaxZoneTiles = 200;

    public readonly float[] Moles;
    public readonly float[] Temp;
    public readonly float[] Vol;
    public readonly byte[] TileFlags;
    public readonly byte[] AdjBits;
    public readonly uint[] AdjSlots;
    public readonly float[] SpecificHeats;
    public readonly float[] MoleDelta;
    public readonly float[] TransferDirs;
    public readonly byte[] FastDone;
    public readonly int[] SlowCycle;
    public readonly byte[] CurDir;
    public readonly float[] CurAmt;
    public readonly uint[] GiverBuf;
    public readonly uint[] TakerBuf;
    public readonly uint[] QueueBuf;
    public readonly uint[] SortIdx;
    public readonly float[] PressureDiff;
    public readonly byte[] PressureDir;
    public readonly uint[] OutCounts;

    public readonly ulong MolesPtr;
    public readonly ulong TempPtr;
    public readonly ulong VolPtr;
    public readonly ulong TileFlagsPtr;
    public readonly ulong AdjBitsPtr;
    public readonly ulong AdjSlotsPtr;
    public readonly ulong SpecificHeatsPtr;
    public readonly ulong MoleDeltaPtr;
    public readonly ulong TransferDirsPtr;
    public readonly ulong FastDonePtr;
    public readonly ulong SlowCyclePtr;
    public readonly ulong CurDirPtr;
    public readonly ulong CurAmtPtr;
    public readonly ulong GiverBufPtr;
    public readonly ulong TakerBufPtr;
    public readonly ulong QueueBufPtr;
    public readonly ulong SortIdxPtr;
    public readonly ulong PressureDiffPtr;
    public readonly ulong PressureDirPtr;
    public readonly ulong OutCountsPtr;

    public MonstermosSoABuffers()
    {
        const int n = MaxZoneTiles;
        Moles = GC.AllocateArray<float>(n * AtmosSoAFlags.GasStride, pinned: true);
        Temp = GC.AllocateArray<float>(n, pinned: true);
        Vol = GC.AllocateArray<float>(n, pinned: true);
        TileFlags = GC.AllocateArray<byte>(n, pinned: true);
        AdjBits = GC.AllocateArray<byte>(n, pinned: true);
        AdjSlots = GC.AllocateArray<uint>(n * 4, pinned: true);
        SpecificHeats = GC.AllocateArray<float>(AtmosSoAFlags.GasStride, pinned: true);
        MoleDelta = GC.AllocateArray<float>(n, pinned: true);
        TransferDirs = GC.AllocateArray<float>(n * 4, pinned: true);
        FastDone = GC.AllocateArray<byte>(n, pinned: true);
        SlowCycle = GC.AllocateArray<int>(n, pinned: true);
        CurDir = GC.AllocateArray<byte>(n, pinned: true);
        CurAmt = GC.AllocateArray<float>(n, pinned: true);
        GiverBuf = GC.AllocateArray<uint>(n, pinned: true);
        TakerBuf = GC.AllocateArray<uint>(n, pinned: true);
        QueueBuf = GC.AllocateArray<uint>(n, pinned: true);
        SortIdx = GC.AllocateArray<uint>(n, pinned: true);
        PressureDiff = GC.AllocateArray<float>(n, pinned: true);
        PressureDir = GC.AllocateArray<byte>(n, pinned: true);
        OutCounts = GC.AllocateArray<uint>(2, pinned: true);

        MolesPtr = AtmosSoAMem.AddrOf(Moles);
        TempPtr = AtmosSoAMem.AddrOf(Temp);
        VolPtr = AtmosSoAMem.AddrOf(Vol);
        TileFlagsPtr = AtmosSoAMem.AddrOf(TileFlags);
        AdjBitsPtr = AtmosSoAMem.AddrOf(AdjBits);
        AdjSlotsPtr = AtmosSoAMem.AddrOf(AdjSlots);
        SpecificHeatsPtr = AtmosSoAMem.AddrOf(SpecificHeats);
        MoleDeltaPtr = AtmosSoAMem.AddrOf(MoleDelta);
        TransferDirsPtr = AtmosSoAMem.AddrOf(TransferDirs);
        FastDonePtr = AtmosSoAMem.AddrOf(FastDone);
        SlowCyclePtr = AtmosSoAMem.AddrOf(SlowCycle);
        CurDirPtr = AtmosSoAMem.AddrOf(CurDir);
        CurAmtPtr = AtmosSoAMem.AddrOf(CurAmt);
        GiverBufPtr = AtmosSoAMem.AddrOf(GiverBuf);
        TakerBufPtr = AtmosSoAMem.AddrOf(TakerBuf);
        QueueBufPtr = AtmosSoAMem.AddrOf(QueueBuf);
        SortIdxPtr = AtmosSoAMem.AddrOf(SortIdx);
        PressureDiffPtr = AtmosSoAMem.AddrOf(PressureDiff);
        PressureDirPtr = AtmosSoAMem.AddrOf(PressureDir);
        OutCountsPtr = AtmosSoAMem.AddrOf(OutCounts);
    }

    public RawMonstermosArgs BuildArgs(int tileCount, bool validateIndices)
    {
        return new RawMonstermosArgs
        {
            MolesPtr = MolesPtr,
            TempPtr = TempPtr,
            VolPtr = VolPtr,
            TileFlagsPtr = TileFlagsPtr,
            AdjBitsPtr = AdjBitsPtr,
            AdjSlotsPtr = AdjSlotsPtr,
            SpecificHeatsPtr = SpecificHeatsPtr,
            MoleDeltaPtr = MoleDeltaPtr,
            TransferDirsPtr = TransferDirsPtr,
            FastDonePtr = FastDonePtr,
            SlowCyclePtr = SlowCyclePtr,
            CurDirPtr = CurDirPtr,
            CurAmtPtr = CurAmtPtr,
            GiverBufPtr = GiverBufPtr,
            TakerBufPtr = TakerBufPtr,
            QueueBufPtr = QueueBufPtr,
            SortIdxPtr = SortIdxPtr,
            PressureDiffPtr = PressureDiffPtr,
            PressureDirPtr = PressureDirPtr,
            OutCountsPtr = OutCountsPtr,
            TileCount = (uint)tileCount,
            Flags = validateIndices ? AtmosSoAFlags.TickValidateIndices : 0u,
        };
    }
}
