// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using System.Runtime.InteropServices;
using Content.Shared.NPC;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Dynamics;
using Transform2 = Robust.Shared.Physics.Transform;

namespace Content.Server.NPC.Pathfinding;

public sealed partial class PathfindingSystem
{
    [StructLayout(LayoutKind.Sequential)]
    private struct NavMask
    {
        public Vector2 Origin;
        public Vector2 Position;
        public float Cos;
        public float Sin;
        public Box2 Bounds;
        public int VertexCount;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ProbeNativeMask(ref NavMask mask, ref Vector2 vertices, ref Vector2 normals);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ProbeTrap();
    private ProbeNativeMask _maskNative = default!;
    private ProbeTrap _maskTrap = default!;
    private int _polyCalls;
    private int _managedCalls;

    private void ProbePoints(int mode, PathfindingBreadcrumb[,] points, List<EntityUid> tileEntities,
        int baseX, int baseY, Vector2 origin, PathfindingBreadcrumbFlag flags)
    {
        Span<PathfindingData> tile = stackalloc PathfindingData[SubStep * SubStep];
        tile.Clear();
        foreach (var ent in tileEntities)
        {
            if (!_fixturesQuery.TryGetComponent(ent, out var fixtures) ||
                !_xformQuery.TryGetComponent(ent, out var xform))
                continue;
            var transform = new Transform2(xform.LocalPosition, xform.LocalRotation);

            uint hits = 0;
            foreach (var fixture in fixtures.Fixtures.Values)
            {
                if (!fixture.Hard)
                    continue;

                var covered = ProbeCoverage(fixture, transform, origin, mode);
                while (covered != 0)
                {
                    var index = BitOperations.TrailingZeroCount(covered);
                    covered &= covered - 1;
                    ref var data = ref tile[index];
                    if ((data.CollisionMask & fixture.CollisionMask) == fixture.CollisionMask &&
                        (data.CollisionLayer & fixture.CollisionLayer) == fixture.CollisionLayer)
                        continue;

                    data.CollisionLayer |= fixture.CollisionLayer;
                    data.CollisionMask |= fixture.CollisionMask;
                    hits |= 1u << index;
                }
            }

            if (hits == 0)
                continue;

            var mask = PathfindingBreadcrumbFlag.None;
            if (_accessQuery.HasComponent(ent))
                mask |= PathfindingBreadcrumbFlag.Access;
            if (_doorQuery.HasComponent(ent))
                mask |= PathfindingBreadcrumbFlag.Door;
            if (_climbableQuery.HasComponent(ent))
                mask |= PathfindingBreadcrumbFlag.Climb;
            var damage = _destructibleQuery.TryGetComponent(ent, out var damageable)
                ? _destructible.DestroyedAt(ent, damageable).Float()
                : 0f;
            while (hits != 0)
            {
                ref var data = ref tile[BitOperations.TrailingZeroCount(hits)];
                hits &= hits - 1;
                data.Flags |= mask;
                data.Damage += damage;
            }
        }

        for (var i = 0; i < tile.Length; i++)
        {
            var px = baseX + i / SubStep;
            var py = baseY + i % SubStep;
            flags |= tile[i].Flags;
            tile[i].Flags = flags;
            points[px, py] = new PathfindingBreadcrumb
            {
                Coordinates = new Vector2i(px, py),
                Data = tile[i],
            };
        }
    }

    private uint ProbeCoverage(Fixture fixture, Transform2 transform, Vector2 origin, int mode)
    {
        var proxies = fixture.Proxies;
        if (mode >= 3 && proxies.Length == 1 && fixture.Shape is PolygonShape poly &&
            poly.VertexCount is >= 3 and <= 8 && poly.Normals.Length == poly.VertexCount)
        {
            if (_probeCapture)
                _polyCalls++;
            var mask = new NavMask
            {
                Origin = origin,
                Position = transform.Position,
                Cos = transform.Quaternion2D.C,
                Sin = transform.Quaternion2D.S,
                Bounds = proxies[0].AABB,
                VertexCount = poly.VertexCount
            };
            if (mode == 4)
                return ProbeManagedPolygon(in mask, poly.Vertices, poly.Normals);
            var vertices = poly.Vertices;
            var norms = poly.Normals;
            var result = _maskNative(ref mask, ref vertices[0], ref norms[0]);
            if (_maskTrap() != 0 || (uint)result > 0xffff)
                throw new InvalidOperationException("Bad mask return code");
            return (uint)result;
        }

        if (_probeCapture)
            _managedCalls++;
        uint hits = 0;
        for (var x = 0; x < SubStep; x++)
        {
            for (var y = 0; y < SubStep; y++)
            {
                var point = origin + new Vector2((float)x / SubStep, (float)y / SubStep);
                foreach (var proxy in proxies)
                {
                    if (!proxy.AABB.Contains(point))
                        continue;
                    if (_fixtures.TestPoint(fixture.Shape, transform, point))
                        hits |= 1u << (x * SubStep + y);
                    break;
                }
            }
        }
        return hits;
    }

    private static uint ProbeManagedPolygon(in NavMask mask, Vector2[] vertices, Vector2[] normals)
    {
        uint hits = 0;
        for (var x = 0; x < SubStep; x++)
        {
            for (var y = 0; y < SubStep; y++)
            {
                var point = mask.Origin + new Vector2((float)x / SubStep, (float)y / SubStep);
                if (!mask.Bounds.Contains(point))
                    continue;
                var local = Transform2.MulT(new Quaternion2D(mask.Cos, mask.Sin), point - mask.Position);
                var j = 0;
                for (; j < mask.VertexCount; j++)
                {
                    if (Vector2.Dot(normals[j], local - vertices[j]) > 0f)
                        break;
                }
                if (j == mask.VertexCount)
                    hits |= 1u << (x * SubStep + y);
            }
        }
        return hits;
    }
}
