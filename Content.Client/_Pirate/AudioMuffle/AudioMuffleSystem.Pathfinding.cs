// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared._Pirate.AudioMuffle;
using Robust.Shared.Utility;

namespace Content.Client._Pirate.AudioMuffle;

public sealed partial class AudioMuffleSystem
{
    private readonly PriorityQueue<MuffleTileData> _frontier = new();
    private bool _pathsDirty;

    public static int ManhattanDistance(Vector2i start, Vector2i end)
    {
        var distance = end - start;
        return Math.Abs(distance.X) + Math.Abs(distance.Y);
    }

    public static float ManhattanDistance(Vector2 start, Vector2 end)
    {
        var distance = end - start;
        return Math.Abs(distance.X) + Math.Abs(distance.Y);
    }

    // True for 4-way orthogonal neighbors only (exactly one of x/y is zero).
    // Excludes diagonals and the center tile.
    private static bool IsOrthogonalNeighbor(int x, int y)
    {
        return (x == 0) != (y == 0);
    }

    // Reuse nodes only for matching coordinates in the immediately preceding graph.
    // Costs and links are always rebuilt, including after a door changes state.
    private Dictionary<Vector2i, MuffleTileData> _previousTiles = new();

    private MuffleTileData GetTileNode(Vector2i indices, MuffleTileData? previous, float cost)
    {
        if (!_previousTiles.TryGetValue(indices, out var node))
            node = new MuffleTileData(indices);

        node.Next.Clear();
        node.Previous = previous;
        node.TotalCost = cost;
        return node;
    }

    // A door can change the best path outside its old branch, in either direction.
    // Coalesce changes from the same frame before the audio jobs read the graph.
    private void InvalidatePathsAt(Vector2i tile)
    {
        if (_pathsDirty || !TileDataDict.TryGetValue(tile, out var data) || data.Previous == null)
            return;

        var cost = data.Previous.TotalCost + 1f + GetTotalTileCost(tile);
        _pathsDirty = !MathHelper.CloseToPercent(cost - data.TotalCost, 0f);
    }

    internal void RefreshPaths()
    {
        if (_pathsDirty && OldPlayerTile is { } root)
            Expand(root);
    }

    private void Expand(Vector2i start)
    {
        if (PlayerGrid is not { } grid || grid.Comp.Deleted)
            return;

        _pathsDirty = false;
        (TileDataDict, _previousTiles) = (_previousTiles, TileDataDict);
        var root = GetTileNode(start, null, 0f);
        TileDataDict[start] = root;
        _frontier.Add(root);

        // Each tile has the same entry cost from every direction. The cheapest
        // predecessor is popped first, so each tile in the audio radius is queued once.
        while (_frontier.Count > 0)
        {
            var node = _frontier.Take();
            for (var x = -1; x <= 1; x++)
            {
                for (var y = -1; y <= 1; y++)
                {
                    if (!IsOrthogonalNeighbor(x, y))
                        continue;

                    var neighbor = node.Indices + new Vector2i(x, y);
                    if (TileDataDict.ContainsKey(neighbor) ||
                        Vector2.Distance(start, neighbor) > AudioRange ||
                        !_map.CollidesWithGrid(grid.Owner, grid.Comp, neighbor))
                        continue;

                    var score = node.TotalCost + 1f + GetTotalTileCost(neighbor);
                    var next = GetTileNode(neighbor, node, score);
                    node.Next.Add(next);
                    TileDataDict[neighbor] = next;
                    _frontier.Add(next);
                }
            }
        }

        _previousTiles.Clear();
    }

    private void AddOrRemoveBlocker(Entity<SoundBlockerComponent> blocker,
        Vector2i indices,
        bool add)
    {
        if (add)
        {
            blocker.Comp.Indices = indices;
            ReverseBlockerIndicesDict.GetOrNew(indices).Add(blocker);
        }
        else if (blocker.Comp.Indices == indices && ReverseBlockerIndicesDict.TryGetValue(indices, out var blockers))
        {
            blocker.Comp.Indices = null;
            blockers.Remove(blocker);
            if (blockers.Count == 0)
                ReverseBlockerIndicesDict.Remove(indices);
        }
        else
            return;

        InvalidatePathsAt(indices);
    }

    public sealed class MuffleTileData(Vector2i indices) : IEquatable<MuffleTileData>, IComparable<MuffleTileData>
    {
        public readonly Vector2i Indices = indices;

        public float TotalCost;

        public MuffleTileData? Previous;

        public HashSet<MuffleTileData> Next = new(4);

        public bool Equals(MuffleTileData? other)
        {
            return other != null && Indices.Equals(other.Indices);
        }

        public override bool Equals(object? obj) => Equals(obj as MuffleTileData);

        public int CompareTo(MuffleTileData? other)
        {
            return other == null ? 1 : other.TotalCost.CompareTo(TotalCost);
        }

        public override int GetHashCode()
        {
            return Indices.GetHashCode();
        }
    }
}
