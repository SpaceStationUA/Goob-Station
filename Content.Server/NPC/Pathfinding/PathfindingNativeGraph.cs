// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Content.Shared.NPC;

namespace Content.Server.NPC.Pathfinding;

internal static class PathNativeConstants
{
    public const int NeighborStride = 16;
    public const int NodeLimit = 512;
    public const int HeapCap = 1 + NodeLimit * NeighborStride + 64; // 8256
    public const int VisitedCap = NodeLimit + 64; // 576
    public const int OutRouteCap = NodeLimit + 16; // 528

    public const int StatusPath = 0;
    public const int StatusNoPath = 1;
    public const int StatusFallback = 2;
    public const int StatusInvalidArgs = -1;

    public const ushort FlagInvalid = 1;
    public const ushort FlagSpace = 2;
    public const ushort FlagDoor = 4;
    public const ushort FlagAccess = 8;
    public const ushort FlagClimb = 16;
    public const ushort BaseFlagMask = FlagInvalid | FlagSpace | FlagDoor | FlagAccess | FlagClimb;

    public const ushort NativeFlagOverflow = 16384;
    public const ushort NativeFlagCrossGrid = 32768;
    public const ushort NativeFlagSentinels = NativeFlagOverflow | NativeFlagCrossGrid;

    public const uint SolveFlagValidateIndices = 1;
}

/// <summary>
/// Direct pointer argument block for path_core_solve_astar / path_core_solve_bfs (200 bytes, matches abi.blood).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct RawPathArgs
{
    public ulong CenterXPtr;
    public ulong CenterYPtr;
    public ulong NodeFlagsPtr;
    public ulong NodeLayerPtr;
    public ulong NodeMaskPtr;
    public ulong NodeDamagePtr;
    public ulong NeighborCountPtr;
    public ulong NeighborsPtr;
    public ulong StampPtr;
    public ulong GScorePtr;
    public ulong CameFromPtr;
    public ulong HeapFPtr;
    public ulong HeapNodePtr;
    public ulong VisitedPtr;
    public ulong OutRoutePtr;
    public ulong OutCountsPtr;

    public uint NodeCount;
    public uint NeighborStride;
    public uint HeapCap;
    public uint VisitedCap;
    public uint OutRouteCap;
    public int StartNode;
    public int EndNode;
    public int CurrentStamp;
    public uint NodeLimit;
    public int ReqLayer;
    public int ReqMask;
    public uint ReqFlags;
    public float EndX;
    public float EndY;
    public float DistanceSq;
    public uint BfsPickSeed;
    public uint SolveFlags;
    public uint Pad0;
}

/// <summary>
/// Scalar parameters for one flat-graph path search shared by the Blood and C# SoA solvers.
/// </summary>
internal readonly struct PathSolveParams
{
    public readonly int StartNode;
    public readonly int EndNode;
    public readonly int CurrentStamp;
    public readonly uint NodeLimit;
    public readonly int ReqLayer;
    public readonly int ReqMask;
    public readonly uint ReqFlags;
    public readonly float EndX;
    public readonly float EndY;
    public readonly float DistanceSq;
    public readonly uint BfsPickSeed;
    public readonly uint SolveFlags;

    public PathSolveParams(
        int startNode,
        int endNode,
        int currentStamp,
        uint nodeLimit,
        int reqLayer,
        int reqMask,
        uint reqFlags,
        float endX,
        float endY,
        float distanceSq,
        uint bfsPickSeed,
        uint solveFlags)
    {
        StartNode = startNode;
        EndNode = endNode;
        CurrentStamp = currentStamp;
        NodeLimit = nodeLimit;
        ReqLayer = reqLayer;
        ReqMask = reqMask;
        ReqFlags = reqFlags;
        EndX = endX;
        EndY = endY;
        DistanceSq = distanceSq;
        BfsPickSeed = bfsPickSeed;
        SolveFlags = solveFlags;
    }
}

/// <summary>
/// Single-threaded flat SoA graph mirroring the live polygons of one grid.
/// All native-facing arrays are pinned via <see cref="GCHandle"/> only on allocation/growth.
/// </summary>
internal sealed class GridNativeGraph : IDisposable
{
    public readonly EntityUid GridUid;

    public float[] CenterX = Array.Empty<float>();
    public float[] CenterY = Array.Empty<float>();
    public ushort[] NodeFlags = Array.Empty<ushort>();
    public int[] NodeLayer = Array.Empty<int>();
    public int[] NodeMask = Array.Empty<int>();
    public float[] NodeDamage = Array.Empty<float>();
    public int[] NeighborCount = Array.Empty<int>();
    public int[] Neighbors = Array.Empty<int>();
    public PathPoly?[] NodePolys = Array.Empty<PathPoly?>();

    public ulong CenterXPtr { get; private set; }
    public ulong CenterYPtr { get; private set; }
    public ulong NodeFlagsPtr { get; private set; }
    public ulong NodeLayerPtr { get; private set; }
    public ulong NodeMaskPtr { get; private set; }
    public ulong NodeDamagePtr { get; private set; }
    public ulong NeighborCountPtr { get; private set; }
    public ulong NeighborsPtr { get; private set; }

    private GCHandle _centerXHandle;
    private GCHandle _centerYHandle;
    private GCHandle _nodeFlagsHandle;
    private GCHandle _nodeLayerHandle;
    private GCHandle _nodeMaskHandle;
    private GCHandle _nodeDamageHandle;
    private GCHandle _neighborCountHandle;
    private GCHandle _neighborsHandle;

    private readonly Stack<int> _freeIds = new();
    private readonly HashSet<PathPoly> _pendingResync = new(ReferenceEqualityComparer.Instance);
    private int _nextSlot;
    private int _activeCount;
    private bool _disposed;

    public int NodeCount => _nextSlot;
    public int Capacity => CenterX.Length;
    public int ActiveNodeCount => _activeCount;
    public int FreeIdCount => _freeIds.Count;

    public GridNativeGraph(EntityUid gridUid, int initialCapacity = 0)
    {
        GridUid = gridUid;
        if (initialCapacity > 0)
            EnsureCapacity(initialCapacity);
    }

    private static int NextCap(int current, int needed)
    {
        var cap = Math.Max(Math.Max(current, 64), 1);
        while (cap < needed)
            cap *= 2;
        return cap;
    }

    private static T[] ResizeArray<T>(T[] old, int newLength)
    {
        var next = new T[newLength];
        var copy = Math.Min(old.Length, newLength);
        if (copy > 0)
            Array.Copy(old, next, copy);
        return next;
    }

    private static ulong Pin<T>(ref GCHandle handle, T[] array)
    {
        if (handle.IsAllocated)
            handle.Free();
        handle = GCHandle.Alloc(array, GCHandleType.Pinned);
        return (ulong)handle.AddrOfPinnedObject();
    }

    private void FreeHandles()
    {
        if (_centerXHandle.IsAllocated) _centerXHandle.Free();
        if (_centerYHandle.IsAllocated) _centerYHandle.Free();
        if (_nodeFlagsHandle.IsAllocated) _nodeFlagsHandle.Free();
        if (_nodeLayerHandle.IsAllocated) _nodeLayerHandle.Free();
        if (_nodeMaskHandle.IsAllocated) _nodeMaskHandle.Free();
        if (_nodeDamageHandle.IsAllocated) _nodeDamageHandle.Free();
        if (_neighborCountHandle.IsAllocated) _neighborCountHandle.Free();
        if (_neighborsHandle.IsAllocated) _neighborsHandle.Free();
    }

    private void PinArrays()
    {
        CenterXPtr = Pin(ref _centerXHandle, CenterX);
        CenterYPtr = Pin(ref _centerYHandle, CenterY);
        NodeFlagsPtr = Pin(ref _nodeFlagsHandle, NodeFlags);
        NodeLayerPtr = Pin(ref _nodeLayerHandle, NodeLayer);
        NodeMaskPtr = Pin(ref _nodeMaskHandle, NodeMask);
        NodeDamagePtr = Pin(ref _nodeDamageHandle, NodeDamage);
        NeighborCountPtr = Pin(ref _neighborCountHandle, NeighborCount);
        NeighborsPtr = Pin(ref _neighborsHandle, Neighbors);
    }

    public void Reserve(int nodeCapacity)
    {
        if (nodeCapacity > 0)
            EnsureCapacity(nodeCapacity);
    }

    private void EnsureCapacity(int needed)
    {
        if (needed <= Capacity)
            return;

        var oldCap = Capacity;
        var cap = NextCap(oldCap, needed);
        FreeHandles();

        CenterX = ResizeArray(CenterX, cap);
        CenterY = ResizeArray(CenterY, cap);
        NodeFlags = ResizeArray(NodeFlags, cap);
        NodeLayer = ResizeArray(NodeLayer, cap);
        NodeMask = ResizeArray(NodeMask, cap);
        NodeDamage = ResizeArray(NodeDamage, cap);
        NeighborCount = ResizeArray(NeighborCount, cap);
        Neighbors = ResizeArray(Neighbors, cap * PathNativeConstants.NeighborStride);
        NodePolys = ResizeArray(NodePolys, cap);

        for (var i = oldCap; i < cap; i++)
            NodeFlags[i] = PathNativeConstants.FlagInvalid;

        PinArrays();
    }

    public bool Owns(PathPoly? poly)
    {
        return poly != null && poly.GraphUid == GridUid;
    }

    public PathPoly? GetPoly(int id)
    {
        return id >= 0 && id < _nextSlot ? NodePolys[id] : null;
    }

    public int AddNode(PathPoly poly)
    {
        if (_disposed || poly.GraphUid != GridUid)
            return -1;
        if ((poly.Data.Flags & PathfindingBreadcrumbFlag.Invalid) != 0)
            return -1;

        if (poly.NativeNodeId >= 0)
        {
            var existing = poly.NativeNodeId;
            if (existing < _nextSlot && ReferenceEquals(NodePolys[existing], poly))
                return existing;
            poly.NativeNodeId = -1;
        }

        int id;
        if (_freeIds.Count > 0)
        {
            id = _freeIds.Pop();
        }
        else
        {
            id = _nextSlot;
            if (id >= Capacity)
                EnsureCapacity(id + 1);
            _nextSlot++;
        }

        poly.NativeNodeId = id;
        NodePolys[id] = poly;
        var center = poly.Box.Center;
        CenterX[id] = center.X;
        CenterY[id] = center.Y;
        NodeFlags[id] = (ushort) ((ushort) poly.Data.Flags & PathNativeConstants.BaseFlagMask);
        NodeLayer[id] = poly.Data.CollisionLayer;
        NodeMask[id] = poly.Data.CollisionMask;
        NodeDamage[id] = poly.Data.Damage;
        NeighborCount[id] = 0;
        var row = id * PathNativeConstants.NeighborStride;
        for (var k = 0; k < PathNativeConstants.NeighborStride; k++)
            Neighbors[row + k] = -1;
        _activeCount++;
        return id;
    }

    public void RemoveNode(PathPoly? poly)
    {
        if (_disposed || poly == null || poly.GraphUid != GridUid)
            return;

        var id = poly.NativeNodeId;
        if (id < 0 || id >= _nextSlot || !ReferenceEquals(NodePolys[id], poly))
            return;

        foreach (var neighbor in poly.Neighbors)
        {
            if (neighbor == null || neighbor.GraphUid != GridUid)
                continue;

            var neighborId = neighbor.NativeNodeId;
            if (neighborId < 0 || neighborId >= _nextSlot)
                continue;

            RemoveNeighborId(neighborId, id);
            _pendingResync.Add(neighbor);
        }

        NodeFlags[id] = PathNativeConstants.FlagInvalid;
        NeighborCount[id] = 0;
        NodePolys[id] = null;
        poly.NativeNodeId = -1;
        _freeIds.Push(id);
        _activeCount--;
    }

    private void RemoveNeighborId(int ownerId, int removedId)
    {
        var count = NeighborCount[ownerId];
        var row = ownerId * PathNativeConstants.NeighborStride;
        for (var i = 0; i < count; i++)
        {
            if (Neighbors[row + i] != removedId)
                continue;

            Neighbors[row + i] = Neighbors[row + count - 1];
            NeighborCount[ownerId] = count - 1;
            return;
        }
    }

    public void UpdateNodeDamage(PathPoly? poly)
    {
        if (_disposed || poly == null || poly.GraphUid != GridUid)
            return;

        var id = poly.NativeNodeId;
        if (id < 0 || id >= _nextSlot || !ReferenceEquals(NodePolys[id], poly))
            return;

        NodeDamage[id] = poly.Data.Damage;
    }

    public void QueueNeighborResync(PathPoly? poly)
    {
        if (_disposed || poly == null || poly.GraphUid != GridUid)
            return;

        var id = poly.NativeNodeId;
        if (id < 0 || id >= _nextSlot || !ReferenceEquals(NodePolys[id], poly))
            return;

        _pendingResync.Add(poly);
    }

    /// <summary>
    /// Recomputes one node's neighbor row and sentinel flags from its live <see cref="PathPoly.Neighbors"/> set.
    /// </summary>
    public void SyncNodeNeighbors(PathPoly? poly)
    {
        if (_disposed || poly == null || poly.GraphUid != GridUid)
            return;

        var id = poly.NativeNodeId;
        if (id < 0 || id >= _nextSlot || !ReferenceEquals(NodePolys[id], poly))
            return;

        var flags = (ushort) ((ushort) poly.Data.Flags & PathNativeConstants.BaseFlagMask);
        var count = 0;
        var overflow = false;
        var crossGrid = false;
        var row = id * PathNativeConstants.NeighborStride;

        foreach (var neighbor in poly.Neighbors)
        {
            if (neighbor == null)
                continue;

            if (neighbor.GraphUid != GridUid)
            {
                crossGrid = true;
                continue;
            }

            var neighborId = neighbor.NativeNodeId;
            if (neighborId < 0 || neighborId >= _nextSlot || !ReferenceEquals(NodePolys[neighborId], neighbor))
                continue;

            if (count < PathNativeConstants.NeighborStride)
            {
                Neighbors[row + count] = neighborId;
                count++;
            }
            else
            {
                overflow = true;
            }
        }

        NeighborCount[id] = count;
        if (overflow)
            flags |= PathNativeConstants.NativeFlagOverflow;
        if (crossGrid)
            flags |= PathNativeConstants.NativeFlagCrossGrid;
        NodeFlags[id] = flags;
    }

    public void FlushPendingNeighborResync()
    {
        if (_disposed || _pendingResync.Count == 0)
            return;

        foreach (var poly in _pendingResync)
            SyncNodeNeighbors(poly);

        _pendingResync.Clear();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        for (var i = 0; i < NodePolys.Length; i++)
        {
            var poly = NodePolys[i];
            if (poly != null && poly.NativeNodeId == i)
                poly.NativeNodeId = -1;
        }

        FreeHandles();
        CenterX = Array.Empty<float>();
        CenterY = Array.Empty<float>();
        NodeFlags = Array.Empty<ushort>();
        NodeLayer = Array.Empty<int>();
        NodeMask = Array.Empty<int>();
        NodeDamage = Array.Empty<float>();
        NeighborCount = Array.Empty<int>();
        Neighbors = Array.Empty<int>();
        NodePolys = Array.Empty<PathPoly?>();
        _freeIds.Clear();
        _pendingResync.Clear();
        _nextSlot = 0;
        _activeCount = 0;
        CenterXPtr = CenterYPtr = NodeFlagsPtr = NodeLayerPtr = 0;
        NodeMaskPtr = NodeDamagePtr = NeighborCountPtr = NeighborsPtr = 0;
    }
}

/// <summary>
/// Per-thread pinned scratch buffers for flat-graph path searches.
/// </summary>
internal sealed class PathNativeScratch : IDisposable
{
    public int[] Stamp = Array.Empty<int>();
    public float[] GScore = Array.Empty<float>();
    public int[] CameFrom = Array.Empty<int>();

    public readonly float[] HeapF;
    public readonly int[] HeapNode;
    public readonly int[] Visited;
    public readonly int[] OutRoute;
    public readonly int[] OutCounts;

    public ulong StampPtr { get; private set; }
    public ulong GScorePtr { get; private set; }
    public ulong CameFromPtr { get; private set; }
    public ulong HeapFPtr { get; private set; }
    public ulong HeapNodePtr { get; private set; }
    public ulong VisitedPtr { get; private set; }
    public ulong OutRoutePtr { get; private set; }
    public ulong OutCountsPtr { get; private set; }

    private GCHandle _stampHandle;
    private GCHandle _gScoreHandle;
    private GCHandle _cameFromHandle;
    private GCHandle _heapFHandle;
    private GCHandle _heapNodeHandle;
    private GCHandle _visitedHandle;
    private GCHandle _outRouteHandle;
    private GCHandle _outCountsHandle;

    public int CurrentStamp;
    private bool _disposed;

    public PathNativeScratch()
    {
        HeapF = new float[PathNativeConstants.HeapCap];
        HeapNode = new int[PathNativeConstants.HeapCap];
        Visited = new int[PathNativeConstants.VisitedCap];
        OutRoute = new int[PathNativeConstants.OutRouteCap];
        OutCounts = new int[4];
        HeapFPtr = Pin(ref _heapFHandle, HeapF);
        HeapNodePtr = Pin(ref _heapNodeHandle, HeapNode);
        VisitedPtr = Pin(ref _visitedHandle, Visited);
        OutRoutePtr = Pin(ref _outRouteHandle, OutRoute);
        OutCountsPtr = Pin(ref _outCountsHandle, OutCounts);
        EnsureNodeCapacity(64);
    }

    private static int NextCap(int current, int needed)
    {
        var cap = Math.Max(current, 64);
        while (cap < needed)
            cap *= 2;
        return cap;
    }

    private static T[] ResizeArray<T>(T[] old, int newLength)
    {
        var next = new T[newLength];
        var copy = Math.Min(old.Length, newLength);
        if (copy > 0)
            Array.Copy(old, next, copy);
        return next;
    }

    private static ulong Pin<T>(ref GCHandle handle, T[] array)
    {
        if (handle.IsAllocated)
            handle.Free();
        handle = GCHandle.Alloc(array, GCHandleType.Pinned);
        return (ulong)handle.AddrOfPinnedObject();
    }

    public void EnsureNodeCapacity(int nodeCount)
    {
        if (_disposed || nodeCount <= Stamp.Length)
            return;

        var cap = NextCap(Stamp.Length, nodeCount);
        if (_stampHandle.IsAllocated) _stampHandle.Free();
        if (_gScoreHandle.IsAllocated) _gScoreHandle.Free();
        if (_cameFromHandle.IsAllocated) _cameFromHandle.Free();

        Stamp = ResizeArray(Stamp, cap);
        GScore = ResizeArray(GScore, cap);
        CameFrom = ResizeArray(CameFrom, cap);

        StampPtr = Pin(ref _stampHandle, Stamp);
        GScorePtr = Pin(ref _gScoreHandle, GScore);
        CameFromPtr = Pin(ref _cameFromHandle, CameFrom);
    }

    public int NextStamp()
    {
        CurrentStamp++;
        if (CurrentStamp == int.MaxValue)
        {
            CurrentStamp = 1;
            Array.Clear(Stamp);
        }
        return CurrentStamp;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (_stampHandle.IsAllocated) _stampHandle.Free();
        if (_gScoreHandle.IsAllocated) _gScoreHandle.Free();
        if (_cameFromHandle.IsAllocated) _cameFromHandle.Free();
        if (_heapFHandle.IsAllocated) _heapFHandle.Free();
        if (_heapNodeHandle.IsAllocated) _heapNodeHandle.Free();
        if (_visitedHandle.IsAllocated) _visitedHandle.Free();
        if (_outRouteHandle.IsAllocated) _outRouteHandle.Free();
        if (_outCountsHandle.IsAllocated) _outCountsHandle.Free();

        Stamp = Array.Empty<int>();
        GScore = Array.Empty<float>();
        CameFrom = Array.Empty<int>();
        StampPtr = GScorePtr = CameFromPtr = 0;
        HeapFPtr = HeapNodePtr = VisitedPtr = OutRoutePtr = OutCountsPtr = 0;
    }
}
