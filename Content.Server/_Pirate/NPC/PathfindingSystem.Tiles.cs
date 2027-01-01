// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared.NPC;
using Robust.Shared.Physics;
using Robust.Shared.Utility;

namespace Content.Server.NPC.Pathfinding;

public sealed partial class PathfindingSystem
{
    private int BuildTile(
        PathfindingBreadcrumb[,] points,
        List<EntityUid> entities,
        int baseX,
        int baseY,
        Vector2 origin,
        PathfindingBreadcrumbFlag flags,
        Span<Box2i> boxes)
    {
        Span<PathfindingData> tile = stackalloc PathfindingData[SubStep * SubStep];
        DebugTools.Assert(tile.Length <= sizeof(uint) * 8); // One hit bit per sample.
        tile.Clear();

        // Pirate: visit entities in the same order for each point, resolving each fixture and transform once.
        foreach (var ent in entities)
        {
            if (!_fixturesQuery.TryGetComponent(ent, out var fixtures) ||
                !_xformQuery.TryGetComponent(ent, out var xform))
                continue;

            var transform = new Transform(xform.LocalPosition, xform.LocalRotation);
            uint hits = 0;
            foreach (var fixture in fixtures.Fixtures.Values)
            {
                if (!fixture.Hard)
                    continue;

                for (var i = 0; i < tile.Length; i++)
                {
                    ref var data = ref tile[i];
                    if ((data.CollisionMask & fixture.CollisionMask) == fixture.CollisionMask &&
                        (data.CollisionLayer & fixture.CollisionLayer) == fixture.CollisionLayer)
                        continue;

                    var point = origin + new Vector2((float) (i / SubStep) / SubStep, (float) (i % SubStep) / SubStep);
                    foreach (var proxy in fixture.Proxies)
                    {
                        if (!proxy.AABB.Contains(point))
                            continue;

                        if (_fixtures.TestPoint(fixture.Shape, transform, point))
                        {
                            data.CollisionLayer |= fixture.CollisionLayer;
                            data.CollisionMask |= fixture.CollisionMask;
                            hits |= 1u << i;
                        }

                        break;
                    }
                }
            }

            if (hits == 0)
                continue;

            var entityFlags = PathfindingBreadcrumbFlag.None;
            if (_accessQuery.HasComponent(ent))
                entityFlags |= PathfindingBreadcrumbFlag.Access;
            if (_doorQuery.HasComponent(ent))
                entityFlags |= PathfindingBreadcrumbFlag.Door;
            if (_climbableQuery.HasComponent(ent))
                entityFlags |= PathfindingBreadcrumbFlag.Climb;

            var damage = _destructibleQuery.TryGetComponent(ent, out var destructible)
                ? _destructible.DestroyedAt(ent, destructible).Float()
                : 0f;

            // Several fixtures on the same entity can hit a point. Count its damage only once.
            while (hits != 0)
            {
                ref var data = ref tile[BitOperations.TrailingZeroCount(hits)];
                hits &= hits - 1;
                data.Flags |= entityFlags;
                data.Damage += damage;
            }
        }

        for (var i = 0; i < tile.Length; i++)
        {
            var x = baseX + i / SubStep;
            var y = baseY + i % SubStep;
            // Preserve the original x-major accumulation of door, access and climb flags within a tile.
            flags |= tile[i].Flags;
            tile[i].Flags = flags;
            points[x, y] = new PathfindingBreadcrumb { Coordinates = new Vector2i(x, y), Data = tile[i] };
        }

        return BuildTileBoxes(tile, boxes);
    }

    internal static int BuildTileBoxes(ReadOnlySpan<PathfindingData> tile, Span<Box2i> boxes)
    {
        // Extend runs in place so polygons retain their first-seen order for the Blood graph.
        Span<int> last = stackalloc int[SubStep];
        last.Fill(-1);
        var count = 0;
        for (var x = 0; x < SubStep; x++)
        {
            var column = tile.Slice(x * SubStep, SubStep);
            for (var y = 0; y < SubStep;)
            {
                var data = column[y];
                var top = y;
                while (top + 1 < SubStep && column[top + 1].Equals(data))
                    top++;

                var index = last[y];
                if (index >= 0 && boxes[index].Right + 1 == x && boxes[index].Top == top &&
                    tile[(x - 1) * SubStep + y].Equals(data))
                {
                    boxes[index].Right = x;
                }
                else
                {
                    last[y] = count;
                    boxes[count++] = new Box2i(x, y, x, top);
                }

                y = top + 1;
            }
        }

        return count;
    }
}
