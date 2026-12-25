// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
namespace Content.Server.NPC.Pathfinding;

/// <summary>
/// Fair C# flat-graph control solver mirroring Tools/native/path-core/solver.blood op-for-op
/// (path.native = 3). Writes the same scratch outputs as the Blood kernel.
/// </summary>
internal static class PathfindingSoASolver
{
    private const int NeighborStride = PathNativeConstants.NeighborStride;
    private const int HeapCap = PathNativeConstants.HeapCap;

    private const uint ReqPrying = 1u << 1;
    private const uint ReqSmashing = 1u << 2;
    private const uint ReqClimbing = 1u << 3;
    private const uint ReqInteract = 1u << 4;

    private static float FloatAbs(float x) => x < 0f ? -x : x;

    private static float OctileDistance(float ax, float ay, float bx, float by)
    {
        var dx = FloatAbs(ax - bx);
        var dy = FloatAbs(ay - by);
        var minD = dx < dy ? dx : dy;
        return dx + dy + (1.41f - 2f) * minD;
    }

    private static float TileModifier(
        ushort endFlags,
        int endLayer,
        int endMask,
        float endDamage,
        int reqLayer,
        int reqMask,
        uint reqFlags)
    {
        var modifier = 1f;
        if ((endFlags & PathNativeConstants.FlagSpace) != 0)
            return 0f;

        if ((reqLayer & endMask) != 0 || (reqMask & endLayer) != 0)
        {
            var isDoor = (endFlags & PathNativeConstants.FlagDoor) != 0;
            var isAccess = (endFlags & PathNativeConstants.FlagAccess) != 0;
            var isClimb = (endFlags & PathNativeConstants.FlagClimb) != 0;

            if (isDoor && !isAccess && (reqFlags & ReqInteract) != 0)
                return modifier + 0.5f;
            if (isDoor && isAccess && (reqFlags & ReqPrying) != 0)
                return modifier + 10f;
            if ((reqFlags & ReqSmashing) != 0 && endDamage > 0f)
                return modifier + 10f + endDamage / 100f;
            if (isClimb && (reqFlags & ReqClimbing) != 0)
                return modifier + 0.5f;
            return 0f;
        }

        return modifier;
    }

    private static float TileCost(GridNativeGraph g, int startId, int endId, in PathSolveParams p)
    {
        var modifier = TileModifier(
            g.NodeFlags[endId],
            g.NodeLayer[endId],
            g.NodeMask[endId],
            g.NodeDamage[endId],
            p.ReqLayer,
            p.ReqMask,
            p.ReqFlags);
        if (modifier == 0f)
            return 0f;
        return modifier * OctileDistance(
            g.CenterX[endId],
            g.CenterY[endId],
            g.CenterX[startId],
            g.CenterY[startId]);
    }

    private static int HeapPush(float[] heapF, int[] heapNode, int heapLen, float f, int node)
    {
        var idx = heapLen;
        heapF[idx] = f;
        heapNode[idx] = node;
        var newLen = heapLen + 1;
        var i = idx;
        while (i > 0)
        {
            var parent = (i - 1) / 2;
            var cf = heapF[i];
            var pf = heapF[parent];
            if (cf < pf)
            {
                var cn = heapNode[i];
                var pn = heapNode[parent];
                heapF[parent] = cf;
                heapNode[parent] = cn;
                heapF[i] = pf;
                heapNode[i] = pn;
                i = parent;
            }
            else
            {
                break;
            }
        }
        return newLen;
    }

    private static void HeapPop(
        float[] heapF,
        int[] heapNode,
        int heapLen,
        out float topF,
        out int topNode,
        out int newLen)
    {
        topF = heapF[0];
        topNode = heapNode[0];
        newLen = heapLen - 1;
        if (newLen <= 0)
            return;

        var lastF = heapF[newLen];
        var lastN = heapNode[newLen];
        var i = 0;
        while (i * 2 + 1 < newLen)
        {
            var left = i * 2 + 1;
            var right = left + 1;
            var smallest = left;
            if (right < newLen && heapF[right] < heapF[left])
                smallest = right;
            if (heapF[smallest] < lastF)
            {
                heapF[i] = heapF[smallest];
                heapNode[i] = heapNode[smallest];
                i = smallest;
            }
            else
            {
                break;
            }
        }
        heapF[i] = lastF;
        heapNode[i] = lastN;
    }

    private static void WriteCounts(int[] outCounts, int routeLen, int expanded, int visitedCount, int chosen)
    {
        outCounts[0] = routeLen;
        outCounts[1] = expanded;
        outCounts[2] = visitedCount;
        outCounts[3] = chosen;
    }

    private static int ReconstructRoute(
        int target,
        int[] cameFrom,
        int[] outRoute,
        int outRouteCap,
        int nodeCount)
    {
        var routeLen = 0;
        var walk = target;
        while (walk != -1)
        {
            if (routeLen >= outRouteCap || routeLen >= nodeCount)
                return -1;
            outRoute[routeLen] = walk;
            routeLen++;
            walk = cameFrom[walk];
        }

        var i = 0;
        while (i < routeLen / 2)
        {
            var j = routeLen - 1 - i;
            var tmp = outRoute[i];
            outRoute[i] = outRoute[j];
            outRoute[j] = tmp;
            i++;
        }

        return routeLen;
    }

    private static bool ValidateHeader(GridNativeGraph g, PathNativeScratch s, in PathSolveParams p, bool isBfs)
    {
        var nodeCount = g.NodeCount;
        if (nodeCount <= 0 || p.CurrentStamp <= 0)
            return false;
        if (s.Stamp.Length < nodeCount || s.GScore.Length < nodeCount || s.CameFrom.Length < nodeCount)
            return false;
        if (p.StartNode < 0 || p.StartNode >= nodeCount)
            return false;
        if (!isBfs && (p.EndNode < 0 || p.EndNode >= nodeCount))
            return false;
        if (isBfs && s.Visited.Length <= 0)
            return false;
        return true;
    }

    public static int SolveAStar(GridNativeGraph g, PathNativeScratch s, in PathSolveParams p)
    {
        if (!ValidateHeader(g, s, p, false))
            return PathNativeConstants.StatusInvalidArgs;

        var nodeCount = g.NodeCount;
        var flags = g.NodeFlags;
        var startNode = p.StartNode;
        var endNode = p.EndNode;
        var outCounts = s.OutCounts;

        var startFlags = flags[startNode];
        if ((startFlags & PathNativeConstants.FlagInvalid) != 0)
        {
            WriteCounts(outCounts, 0, 0, 0, -1);
            return PathNativeConstants.StatusNoPath;
        }

        var endFlags = flags[endNode];
        if ((endFlags & PathNativeConstants.FlagInvalid) != 0)
        {
            WriteCounts(outCounts, 0, 0, 0, -1);
            return PathNativeConstants.StatusNoPath;
        }

        if ((startFlags & PathNativeConstants.NativeFlagSentinels) != 0 ||
            (endFlags & PathNativeConstants.NativeFlagSentinels) != 0)
        {
            return PathNativeConstants.StatusFallback;
        }

        var validate = (p.SolveFlags & PathNativeConstants.SolveFlagValidateIndices) != 0;
        var stampVal = p.CurrentStamp;
        var stamp = s.Stamp;
        var gScore = s.GScore;
        var cameFrom = s.CameFrom;
        var heapF = s.HeapF;
        var heapNode = s.HeapNode;
        var outRoute = s.OutRoute;
        var outRouteCap = outRoute.Length;
        var neighborCount = g.NeighborCount;
        var neighbors = g.Neighbors;
        var centersX = g.CenterX;
        var centersY = g.CenterY;
        var heuristicScale = 1f + 1f / 1000f;
        var endCx = centersX[endNode];
        var endCy = centersY[endNode];

        stamp[startNode] = stampVal;
        gScore[startNode] = 0f;
        cameFrom[startNode] = -1;
        var heapLen = 0;
        heapLen = HeapPush(heapF, heapNode, heapLen, 0f, startNode);

        var expanded = 0;
        var arrived = false;
        var currentNode = startNode;

        while (heapLen > 0 && (uint) expanded < p.NodeLimit)
        {
            HeapPop(heapF, heapNode, heapLen, out _, out currentNode, out heapLen);
            expanded++;

            var cx = centersX[currentNode];
            var cy = centersY[currentNode];
            var ex = cx - p.EndX;
            var ey = cy - p.EndY;
            var inDistance = p.DistanceSq > 0f && (ex * ex + ey * ey) <= p.DistanceSq;
            if (inDistance || currentNode == endNode)
            {
                arrived = true;
                break;
            }

            var curFlags = flags[currentNode];
            if ((curFlags & PathNativeConstants.NativeFlagSentinels) != 0)
                return PathNativeConstants.StatusFallback;

            var nbCount = neighborCount[currentNode];
            if (nbCount < 0 || nbCount > NeighborStride)
                return validate ? PathNativeConstants.StatusInvalidArgs : PathNativeConstants.StatusFallback;

            var currentG = gScore[currentNode];
            var row = currentNode * NeighborStride;
            for (var k = 0; k < nbCount; k++)
            {
                var nb = neighbors[row + k];
                if (nb < 0 || nb >= nodeCount)
                    return validate ? PathNativeConstants.StatusInvalidArgs : PathNativeConstants.StatusFallback;

                var nbFlags = flags[nb];
                if ((nbFlags & PathNativeConstants.FlagInvalid) != 0)
                    continue;

                var tileCost = TileCost(g, currentNode, nb, in p);
                if (tileCost == 0f)
                    continue;

                var gVal = currentG + tileCost;
                if (stamp[nb] == stampVal && gVal >= gScore[nb])
                    continue;

                stamp[nb] = stampVal;
                gScore[nb] = gVal;
                cameFrom[nb] = currentNode;

                var h = OctileDistance(endCx, endCy, centersX[nb], centersY[nb]) * heuristicScale;
                if (heapLen >= HeapCap)
                    return PathNativeConstants.StatusFallback;
                heapLen = HeapPush(heapF, heapNode, heapLen, gVal + h, nb);
            }
        }

        if (!arrived)
        {
            WriteCounts(outCounts, 0, expanded, 0, -1);
            return PathNativeConstants.StatusNoPath;
        }

        var routeLen = ReconstructRoute(currentNode, cameFrom, outRoute, outRouteCap, nodeCount);
        if (routeLen < 0)
            return PathNativeConstants.StatusFallback;

        WriteCounts(outCounts, routeLen, expanded, 0, currentNode);
        return PathNativeConstants.StatusPath;
    }

    public static int SolveBfs(GridNativeGraph g, PathNativeScratch s, in PathSolveParams p)
    {
        if (!ValidateHeader(g, s, p, true))
            return PathNativeConstants.StatusInvalidArgs;

        var nodeCount = g.NodeCount;
        var flags = g.NodeFlags;
        var startNode = p.StartNode;
        var outCounts = s.OutCounts;

        var startFlags = flags[startNode];
        if ((startFlags & PathNativeConstants.FlagInvalid) != 0)
        {
            WriteCounts(outCounts, 0, 0, 0, -1);
            return PathNativeConstants.StatusNoPath;
        }

        if ((startFlags & PathNativeConstants.NativeFlagSentinels) != 0)
            return PathNativeConstants.StatusFallback;

        var validate = (p.SolveFlags & PathNativeConstants.SolveFlagValidateIndices) != 0;
        var stampVal = p.CurrentStamp;
        var stamp = s.Stamp;
        var gScore = s.GScore;
        var cameFrom = s.CameFrom;
        var heapF = s.HeapF;
        var heapNode = s.HeapNode;
        var visited = s.Visited;
        var visitedCap = visited.Length;
        var outRoute = s.OutRoute;
        var outRouteCap = outRoute.Length;
        var neighborCount = g.NeighborCount;
        var neighbors = g.Neighbors;
        var centersX = g.CenterX;
        var centersY = g.CenterY;

        stamp[startNode] = stampVal;
        gScore[startNode] = 0f;
        cameFrom[startNode] = -1;

        var visitedCount = 0;
        if (visitedCount >= visitedCap)
            return PathNativeConstants.StatusFallback;
        visited[visitedCount] = startNode;
        visitedCount++;

        var heapLen = 0;
        heapLen = HeapPush(heapF, heapNode, heapLen, 0f, startNode);

        var expanded = 0;
        while (heapLen > 0 && (uint) expanded < p.NodeLimit)
        {
            HeapPop(heapF, heapNode, heapLen, out _, out var currentNode, out heapLen);
            expanded++;

            var curFlags = flags[currentNode];
            if ((curFlags & PathNativeConstants.NativeFlagSentinels) != 0)
                return PathNativeConstants.StatusFallback;

            var nbCount = neighborCount[currentNode];
            if (nbCount < 0 || nbCount > NeighborStride)
                return validate ? PathNativeConstants.StatusInvalidArgs : PathNativeConstants.StatusFallback;

            var currentG = gScore[currentNode];
            var row = currentNode * NeighborStride;
            for (var k = 0; k < nbCount; k++)
            {
                var nb = neighbors[row + k];
                if (nb < 0 || nb >= nodeCount)
                    return validate ? PathNativeConstants.StatusInvalidArgs : PathNativeConstants.StatusFallback;

                var nbFlags = flags[nb];
                if ((nbFlags & PathNativeConstants.FlagInvalid) != 0)
                    continue;

                var tileCost = TileCost(g, currentNode, nb, in p);
                if (tileCost == 0f)
                    continue;

                var gVal = currentG + tileCost;
                var wasStamped = stamp[nb] == stampVal;
                if (wasStamped && gVal >= gScore[nb])
                    continue;

                if (!wasStamped)
                {
                    if (visitedCount >= visitedCap)
                        return PathNativeConstants.StatusFallback;
                    visited[visitedCount] = nb;
                    visitedCount++;
                }

                stamp[nb] = stampVal;
                gScore[nb] = gVal;
                cameFrom[nb] = currentNode;

                if (heapLen >= HeapCap)
                    return PathNativeConstants.StatusFallback;
                heapLen = HeapPush(heapF, heapNode, heapLen, gVal, nb);
            }
        }

        if (visitedCount == 0)
        {
            WriteCounts(outCounts, 0, expanded, 0, -1);
            return PathNativeConstants.StatusNoPath;
        }

        var target = visited[(int) (p.BfsPickSeed % (uint) visitedCount)];
        var routeLen = ReconstructRoute(target, cameFrom, outRoute, outRouteCap, nodeCount);
        if (routeLen < 0)
            return PathNativeConstants.StatusFallback;

        WriteCounts(outCounts, routeLen, expanded, visitedCount, target);
        return PathNativeConstants.StatusPath;
    }
}
