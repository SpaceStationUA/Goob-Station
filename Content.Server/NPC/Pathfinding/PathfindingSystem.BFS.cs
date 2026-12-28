// SPDX-License-Identifier: MIT

using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.Server.NPC.Pathfinding;

public sealed partial class PathfindingSystem
{
    private PathResult UpdateBFSPath(IRobustRandom random, BFSPathRequest request)
    {
        if (request.Task.IsCanceled)
        {
            return PathResult.NoPath;
        }

        // TODO: Need partial planning that uses best node.
        PathPoly? currentNode = null;

        // First run
        if (!request.Started)
        {
            request.StartSearch();
        }
        // Re-validate nodes
        else
        {
            // Theoretically this shouldn't be happening, but practically...
            if (request.Frontier.Count == 0)
            {
                return PathResult.NoPath;
            }

            (_, currentNode) = request.Frontier.Peek();

            if (!currentNode.IsValid())
            {
                return PathResult.NoPath;
            }

            // Re-validate parents too.
            if (request.CameFrom.TryGetValue(currentNode, out var parentNode) && !parentNode.IsValid())
            {
                return PathResult.NoPath;
            }
        }

        DebugTools.Assert(!request.Task.IsCompleted);
        var stopwatch = request.Stopwatch;
        stopwatch.Restart();

        var startNode = GetPoly(request.Start);

        if (startNode == null)
        {
            return PathResult.NoPath;
        }

        var frontier = request.Frontier;
        var costSoFar = request.CostSoFar;
        var cameFrom = request.CameFrom;

        frontier.Add((0.0f, startNode));
        costSoFar[startNode] = 0.0f;
        var count = 0;

        while (frontier.Count > 0 && count < NodeLimit && count < request.ExpansionLimit)
        {
            // Handle whether we need to pause if we've taken too long
            if (count % 20 == 0 && count > 0 && stopwatch.Elapsed > PathTime)
            {
                // I had this happen once in testing but I don't think it should be possible?
                DebugTools.Assert(frontier.Count > 0);
                return PathResult.Continuing;
            }

            count++;

            // Actual pathfinding here
            (_, currentNode) = frontier.Take();

            var currentCost = costSoFar[currentNode];

            foreach (var neighbor in currentNode.Neighbors)
            {
                var tileCost = GetTileCost(request, currentNode, neighbor);

                if (tileCost.Equals(0f))
                {
                    continue;
                }

                // f = g + h
                // gScore is distance to the start node
                // hScore is distance to the end node
                var gScore = currentCost + tileCost;
                if (costSoFar.TryGetValue(neighbor, out var nextValue) && gScore >= nextValue)
                {
                    continue;
                }

                cameFrom[neighbor] = currentNode;
                costSoFar[neighbor] = gScore;
                frontier.Add((gScore, neighbor));
            }
        }

        if (costSoFar.Count == 0)
        {
            return PathResult.NoPath;
        }

        // Pick a random node to use?
        int targetIndex;
        lock (random)
        {
            targetIndex = random.Next(costSoFar.Count);
        }

        PathPoly? picked = null;
        var index = 0;
        foreach (var key in costSoFar.Keys)
        {
            if (index++ == targetIndex)
            {
                picked = key;
                break;
            }
        }

        if (picked == null)
        {
            return PathResult.NoPath;
        }

        var route = ReconstructPath(cameFrom, picked);

        foreach (var node in route)
        {
            // Due to partial planning some nodes may have been invalidated.
            if (!node.IsValid())
            {
                return PathResult.NoPath;
            }
        }

        DebugTools.Assert(route.Count > 0);
        request.Polys = route;
        return PathResult.Path;
    }
}
