// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Content.Goobstation.Common.CCVar;
using Content.IntegrationTests.Pair;
using Content.Server.NPC.Pathfinding;
using Content.Shared.Coordinates;
using Content.Shared.NPC;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Log;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class PathfindingNativeParityTest
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate uint AbiVersionDelegate();

    private const PathFlags RequestFlags =
        PathFlags.Interact | PathFlags.Prying | PathFlags.Climbing;

    private static string RequirePathCoreLib()
    {
        var env = Environment.GetEnvironmentVariable("PATH_CORE_LIB");
        if (!string.IsNullOrWhiteSpace(env))
        {
            Assert.That(File.Exists(env), Is.True, $"PATH_CORE_LIB does not exist: {env}");
            return env;
        }

        var fileName = OperatingSystem.IsWindows() ? "path_core.dll" :
            OperatingSystem.IsMacOS() ? "libpath_core.dylib" : "libpath_core.so";
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir != null; i++)
        {
            var candidate = Path.Combine(dir.FullName, "Tools", "native", "path-core", fileName);
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CI")))
            Assert.Ignore($"Local native test requires {fileName}. Build it or set PATH_CORE_LIB.");

        Assert.Fail($"Could not locate {fileName} under Tools/native/path-core/. Build it with blood build first or set PATH_CORE_LIB.");
        return string.Empty;
    }

    [Test]
    public void TestAbiLayoutAndVersion()
    {
        Assert.That(Marshal.SizeOf<RawPathArgs>(), Is.EqualTo(200));
        var libPath = RequirePathCoreLib();
        Assert.That(NativeLibrary.TryLoad(libPath, out var handle), Is.True, $"Failed to load {libPath}");
        try
        {
            Assert.That(NativeLibrary.TryGetExport(handle, "path_core_abi_version", out var versionPtr), Is.True);
            var version = Marshal.GetDelegateForFunctionPointer<AbiVersionDelegate>(versionPtr)();
            Assert.That(version, Is.EqualTo(1u));
        }
        finally
        {
            NativeLibrary.Free(handle);
        }
    }

    private static async Task<(EntityUid GridUid, MapGridComponent GridComp)> CreateTiledGrid(
        TestPair pair,
        int width,
        int height)
    {
        EntityUid gridUid = default;
        MapGridComponent gridComp = default!;
        var server = pair.Server;
        var mapSys = server.System<SharedMapSystem>();

        await server.WaitAssertion(() =>
        {
            var mapUid = mapSys.CreateMap(out var mapId);
            var grid = mapSys.CreateGridEntity(mapId);
            gridUid = grid.Owner;
            gridComp = grid.Comp;
            for (var x = 0; x < width; x++)
            {
                for (var y = 0; y < height; y++)
                    mapSys.SetTile(gridUid, gridComp, new Vector2i(x, y), new Tile(1));
            }
        });

        return (gridUid, gridComp);
    }

    private static EntityCoordinates TileCenter(EntityUid gridUid, int x, int y)
    {
        return new EntityCoordinates(gridUid, new Vector2(x + 0.5f, y + 0.5f));
    }

    private static async Task<PathResultEvent> RunPathQuery(TestPair pair, PathRequest request)
    {
        Task<PathResultEvent> task = null!;
        await pair.Server.WaitAssertion(() =>
        {
            task = pair.Server.System<PathfindingSystem>().GetPathForTests(request);
        });

        for (var i = 0; i < 240 && !task.IsCompleted; i++)
            await pair.Server.WaitRunTicks(1);

        PathResultEvent result = null!;
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(task.IsCompleted, Is.True, "Path request did not complete in time");
            if (task.IsFaulted)
                throw task.Exception!;
            Assert.That(task.IsCompletedSuccessfully, Is.True);
            result = task.GetAwaiter().GetResult();
        });
        return result;
    }

    private static async Task ValidateRouteAsync(
        TestPair pair,
        PathResultEvent result,
        EntityCoordinates start,
        EntityCoordinates? end,
        float range,
        bool checkEnd)
    {
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(result.Result, Is.EqualTo(PathResult.Path));
            Assert.That(result.Path, Is.Not.Null);
            Assert.That(result.Path.Count, Is.GreaterThan(0));
            for (var i = 0; i < result.Path.Count; i++)
                Assert.That(result.Path[i].IsValid(), Is.True, $"route node {i} invalid");

            Assert.That(result.Path[0].Box.Contains(start.Position), Is.True,
                "route does not start at requested start");

            for (var i = 1; i < result.Path.Count; i++)
            {
                Assert.That(result.Path[i - 1].Neighbors.Contains(result.Path[i]), Is.True,
                    $"route missing edge {i - 1}->{i}");
            }

            if (checkEnd && end.HasValue)
            {
                var last = result.Path[^1];
                var arrived = last.Box.Contains(end.Value.Position) ||
                              Vector2.DistanceSquared(last.Box.Center, end.Value.Position) <= range * range + 1e-4f;
                Assert.That(arrived, Is.True, "route does not arrive at requested end/range");
            }
        });
    }

    private static async Task SetModeAndResetCounters(TestPair pair, int mode)
    {
        await pair.Server.WaitAssertion(() =>
        {
            pair.Server.CfgMan.SetCVar(PathfindingNativeCVars.PathNative, mode);
            pair.Server.System<PathfindingSystem>().ResetNativeCounters();
        });
    }

    private static async Task WaitGridSettle(TestPair pair, int ticks = 40)
    {
        await pair.Server.WaitRunTicks(ticks);
    }

    [Test]
    public async Task GetPolyUsesTheTileJustBelowNegativeBoundaries()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var maps = server.System<SharedMapSystem>();
        var paths = server.System<PathfindingSystem>();
        var (grid, comp) = await CreateTiledGrid(pair, 1, 1);
        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(GoobCVars.DisablePathfinding, false);
            maps.SetTile(grid, comp, new Vector2i(-1, 0), new Tile(1));
            maps.SetTile(grid, comp, new Vector2i(0, -1), new Tile(1));
            maps.SetTile(grid, comp, new Vector2i(-1, -1), new Tile(1));
            maps.SetTile(grid, comp, new Vector2i(-2, 0), new Tile(1));
        });
        await WaitGridSettle(pair);

        await server.WaitAssertion(() =>
        {
            void Check(float x, float y, int tileX, int tileY)
            {
                var expected = paths.GetPoly(TileCenter(grid, tileX, tileY));
                Assert.That(expected, Is.Not.Null);
                var actual = paths.GetPoly(new EntityCoordinates(grid, new Vector2(x, y)));
                Assert.That(actual, Is.SameAs(expected), $"Position ({x}, {y})");
            }

            Check(-1e-7f, 0.5f, -1, 0);
            Check(0.5f, -1e-7f, 0, -1);
            Check(-1e-7f, -1e-7f, -1, -1);
            Check(MathF.BitDecrement(-1f), 0.5f, -2, 0);
            Check(-1f, 0.5f, -1, 0);
            Check(0f, 0f, 0, 0);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TestModesParityOnWallsDoorsLongPathsAndBfs()
    {
        var libPath = RequirePathCoreLib();
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapSys = server.System<SharedMapSystem>();
        var pathSys = server.System<PathfindingSystem>();

        const int width = 28;
        const int height = 10;
        var (gridUid, gridComp) = await CreateTiledGrid(pair, width, height);

        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(GoobCVars.DisablePathfinding, false);
            server.CfgMan.SetCVar(PathfindingNativeCVars.PathNativeLib, libPath);
            server.CfgMan.SetCVar(PathfindingNativeCVars.PathNative, 0);
            pathSys.ResetNativeForTests();

            // Perimeter walls.
            for (var x = 0; x < width; x++)
            {
                entMan.SpawnAtPosition("WallSolid", mapSys.GridTileToLocal(gridUid, gridComp, new Vector2i(x, 0)));
                entMan.SpawnAtPosition("WallSolid", mapSys.GridTileToLocal(gridUid, gridComp, new Vector2i(x, height - 1)));
            }
            for (var y = 1; y < height - 1; y++)
            {
                entMan.SpawnAtPosition("WallSolid", mapSys.GridTileToLocal(gridUid, gridComp, new Vector2i(0, y)));
                entMan.SpawnAtPosition("WallSolid", mapSys.GridTileToLocal(gridUid, gridComp, new Vector2i(width - 1, y)));
            }

            // Internal dividing walls with airlock doors at (10,4) and (18,6).
            for (var y = 1; y < height - 1; y++)
            {
                if (y == 4)
                {
                    entMan.SpawnAtPosition("Airlock", mapSys.GridTileToLocal(gridUid, gridComp, new Vector2i(10, y)));
                }
                else
                {
                    entMan.SpawnAtPosition("WallSolid", mapSys.GridTileToLocal(gridUid, gridComp, new Vector2i(10, y)));
                }

                if (y == 6)
                {
                    entMan.SpawnAtPosition("Airlock", mapSys.GridTileToLocal(gridUid, gridComp, new Vector2i(18, y)));
                }
                else
                {
                    entMan.SpawnAtPosition("WallSolid", mapSys.GridTileToLocal(gridUid, gridComp, new Vector2i(18, y)));
                }
            }
        });

        await WaitGridSettle(pair);

        await server.WaitAssertion(() =>
        {
            var comp = entMan.GetComponent<GridPathfindingComponent>(gridUid);
            Assert.That(comp.Chunks.Count, Is.GreaterThan(0));
            Assert.That(comp.NativeGraph, Is.Null);
        });

        var aStarTiles = new (int sx, int sy, int ex, int ey)[]
        {
            (3, 2, 24, 7),
            (4, 7, 25, 2),
            (2, 4, 15, 6),
            (13, 1, 24, 8),
            (5, 5, 23, 4),
        };
        var bfsTiles = new (int x, int y)[]
        {
            (3, 6),
            (5, 3),
            (12, 5),
            (20, 4),
        };

        var layer = PathfindingSystem.PathfindingCollisionLayer;
        var mask = PathfindingSystem.PathfindingCollisionMask;
        PathResult[]? baselineResults = null;
        var baselineAStarCount = aStarTiles.Length;

        foreach (var mode in new[] { 0, 3, 2, 1 })
        {
            await SetModeAndResetCounters(pair, mode);
            var modeResults = new List<PathResult>(aStarTiles.Length + bfsTiles.Length);

            foreach (var (sx, sy, ex, ey) in aStarTiles)
            {
                var start = TileCenter(gridUid, sx, sy);
                var end = TileCenter(gridUid, ex, ey);
                var request = new AStarPathRequest(
                    start, end, RequestFlags, 0.5f, layer, mask, CancellationToken.None);
                var result = await RunPathQuery(pair, request);
                modeResults.Add(result.Result);
                if (result.Result == PathResult.Path)
                    await ValidateRouteAsync(pair, result, start, end, 0.5f, true);
            }

            foreach (var (x, y) in bfsTiles)
            {
                var start = TileCenter(gridUid, x, y);
                var request = new BFSPathRequest(
                    20f, 40, start, RequestFlags, layer, mask, CancellationToken.None);
                var result = await RunPathQuery(pair, request);
                modeResults.Add(result.Result);
                if (result.Result == PathResult.Path)
                    await ValidateRouteAsync(pair, result, start, null, 0f, false);
            }

            if (mode == 0)
            {
                baselineResults = modeResults.ToArray();
                Assert.That(baselineResults.Length, Is.EqualTo(aStarTiles.Length + bfsTiles.Length));
            }
            else
            {
                Assert.That(baselineResults, Is.Not.Null);
                for (var i = 0; i < modeResults.Count; i++)
                {
                    Assert.That(modeResults[i], Is.EqualTo(baselineResults![i]),
                        $"mode {mode} query {i} result mismatch (expected {baselineResults[i]}, got {modeResults[i]})");
                }
            }

            await server.WaitAssertion(() =>
            {
                switch (mode)
                {
                    case 0:
                        Assert.That(pathSys.NativeAStarRuns, Is.EqualTo(0));
                        Assert.That(pathSys.NativeBfsRuns, Is.EqualTo(0));
                        Assert.That(pathSys.CSharpSoAAStarRuns, Is.EqualTo(0));
                        Assert.That(pathSys.CSharpSoABfsRuns, Is.EqualTo(0));
                        Assert.That(entMan.GetComponent<GridPathfindingComponent>(gridUid).NativeGraph, Is.Null);
                        break;
                    case 3:
                        Assert.That(pathSys.CSharpSoAAStarRuns, Is.EqualTo(baselineAStarCount));
                        Assert.That(pathSys.CSharpSoABfsRuns, Is.EqualTo(bfsTiles.Length));
                        Assert.That(pathSys.NativeAStarRuns, Is.EqualTo(0));
                        Assert.That(pathSys.NativeBfsRuns, Is.EqualTo(0));
                        Assert.That(pathSys.NativeFallbacks, Is.EqualTo(0));
                        Assert.That(entMan.GetComponent<GridPathfindingComponent>(gridUid).NativeGraph, Is.Not.Null);
                        break;
                    case 2:
                        Assert.That(pathSys.NativeAStarRuns, Is.EqualTo(baselineAStarCount));
                        Assert.That(pathSys.NativeBfsRuns, Is.EqualTo(bfsTiles.Length));
                        Assert.That(pathSys.NativeFallbacks, Is.EqualTo(0));
                        Assert.That(entMan.GetComponent<GridPathfindingComponent>(gridUid).NativeGraph, Is.Not.Null);
                        break;
                    case 1:
                        Assert.That(pathSys.NativeShadowChecks, Is.EqualTo(baselineAStarCount + bfsTiles.Length));
                        Assert.That(pathSys.NativeShadowMismatches, Is.EqualTo(0));
                        Assert.That(pathSys.NativeFallbacks, Is.EqualTo(0));
                        Assert.That(entMan.GetComponent<GridPathfindingComponent>(gridUid).NativeGraph, Is.Not.Null);
                        break;
                }
            });

        }

        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(PathfindingNativeCVars.PathNative, 0);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TestIncrementalRebuildUpdatesNativeGraphAndRoutes()
    {
        var libPath = RequirePathCoreLib();
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapSys = server.System<SharedMapSystem>();
        var pathSys = server.System<PathfindingSystem>();
        var physicsSys = server.System<SharedPhysicsSystem>();

        const int width = 22;
        const int height = 5;
        var (gridUid, gridComp) = await CreateTiledGrid(pair, width, height);
        EntityUid middleWall = default;
        EntityUid adjacentWall = default;

        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(GoobCVars.DisablePathfinding, false);
            server.CfgMan.SetCVar(PathfindingNativeCVars.PathNativeLib, libPath);
            server.CfgMan.SetCVar(PathfindingNativeCVars.PathNative, 0);
            pathSys.ResetNativeForTests();

            for (var x = 0; x < width; x++)
            {
                entMan.SpawnAtPosition("WallSolid", mapSys.GridTileToLocal(gridUid, gridComp, new Vector2i(x, 0)));
                entMan.SpawnAtPosition("WallSolid", mapSys.GridTileToLocal(gridUid, gridComp, new Vector2i(x, height - 1)));
            }
            for (var y = 1; y < height - 1; y++)
            {
                entMan.SpawnAtPosition("WallSolid", mapSys.GridTileToLocal(gridUid, gridComp, new Vector2i(0, y)));
                entMan.SpawnAtPosition("WallSolid", mapSys.GridTileToLocal(gridUid, gridComp, new Vector2i(width - 1, y)));
            }

            for (var y = 1; y < height - 1; y++)
            {
                var wall = entMan.SpawnAtPosition("WallSolid",
                    mapSys.GridTileToLocal(gridUid, gridComp, new Vector2i(10, y)));
                if (y == 2)
                    middleWall = wall;
            }
            adjacentWall = entMan.SpawnAtPosition("WallSolid", TileCenter(gridUid, 11, 2));
        });

        await WaitGridSettle(pair);

        await SetModeAndResetCounters(pair, 2);

        var start = TileCenter(gridUid, 2, 2);
        var end = TileCenter(gridUid, 19, 2);
        var layer = PathfindingSystem.PathfindingCollisionLayer;
        var mask = PathfindingSystem.PathfindingCollisionMask;

        var sealedResult = await RunPathQuery(pair, new AStarPathRequest(
            start, end, RequestFlags, 0.5f, layer, mask, CancellationToken.None));
        Assert.That(sealedResult.Result, Is.EqualTo(PathResult.NoPath));

        GridNativeGraph? graphBefore = null;
        await server.WaitAssertion(() =>
        {
            var comp = entMan.GetComponent<GridPathfindingComponent>(gridUid);
            graphBefore = comp.NativeGraph;
            Assert.That(graphBefore, Is.Not.Null);
            Assert.That(pathSys.NativeAStarRuns, Is.GreaterThan(0));
            Assert.That(pathSys.NativeFallbacks, Is.EqualTo(0));
        });

        // Two adjacent replacements must link even when the second has no node ID yet.
        var wallFixtures = entMan.GetComponent<FixturesComponent>(middleWall);
        var wallFixture = wallFixtures.Fixtures["fix1"];
        var adjacentFixtures = entMan.GetComponent<FixturesComponent>(adjacentWall);
        var adjacentFixture = adjacentFixtures.Fixtures["fix1"];
        var wallLayer = wallFixture.CollisionLayer;
        await server.WaitAssertion(() =>
        {
            physicsSys.SetCollisionLayer(middleWall, "fix1", wallFixture, 0, wallFixtures);
            physicsSys.SetCollisionLayer(adjacentWall, "fix1", adjacentFixture, 0, adjacentFixtures);
        });
        await WaitGridSettle(pair);

        await SetModeAndResetCounters(pair, 2);
        var openedResult = await RunPathQuery(pair, new AStarPathRequest(
            start, end, RequestFlags, 0.5f, layer, mask, CancellationToken.None));
        Assert.That(openedResult.Result, Is.EqualTo(PathResult.Path));
        await ValidateRouteAsync(pair, openedResult, start, end, 0.5f, true);
        await server.WaitAssertion(() =>
        {
            var comp = entMan.GetComponent<GridPathfindingComponent>(gridUid);
            Assert.That(comp.NativeGraph, Is.SameAs(graphBefore), "UpdateGrid rebuilt NativeGraph instead of syncing incrementally");
            var graph = comp.NativeGraph!;
            // Check the new nodes and both unchanged neighbors, including traversal order.
            for (var x = 9; x <= 12; x++)
            {
                var poly = pathSys.GetPoly(TileCenter(gridUid, x, 2))!;
                var id = poly.NativeNodeId;
                Assert.That(graph.GetPoly(id), Is.SameAs(poly));
                Assert.That(graph.NeighborCount[id], Is.EqualTo(poly.Neighbors.Count));
                var row = id * PathNativeConstants.NeighborStride;
                foreach (var neighbor in poly.Neighbors)
                    Assert.That(graph.Neighbors[row++], Is.EqualTo(neighbor.NativeNodeId));
            }
            Assert.That(pathSys.NativeAStarRuns, Is.GreaterThan(0));
            Assert.That(pathSys.NativeFallbacks, Is.EqualTo(0));
        });

        // Mode 1 runs the baseline and shadow-verifies against the incrementally updated native graph.
        await SetModeAndResetCounters(pair, 1);
        var shadowOpened = await RunPathQuery(pair, new AStarPathRequest(
            start, end, RequestFlags, 0.5f, layer, mask, CancellationToken.None));
        Assert.That(shadowOpened.Result, Is.EqualTo(PathResult.Path));
        await server.WaitAssertion(() =>
        {
            var comp = entMan.GetComponent<GridPathfindingComponent>(gridUid);
            Assert.That(comp.NativeGraph, Is.SameAs(graphBefore));
            Assert.That(pathSys.NativeShadowChecks, Is.GreaterThan(0));
            Assert.That(pathSys.NativeShadowMismatches, Is.EqualTo(0));
            Assert.That(pathSys.NativeFallbacks, Is.EqualTo(0));
        });

        // Re-enable the wall collision -> path seals again via incremental sync.
        await server.WaitAssertion(() =>
        {
            physicsSys.SetCollisionLayer(middleWall, "fix1", wallFixture, wallLayer, wallFixtures);
            physicsSys.SetCollisionLayer(adjacentWall, "fix1", adjacentFixture, wallLayer, adjacentFixtures);
        });
        await WaitGridSettle(pair);

        await SetModeAndResetCounters(pair, 2);
        var resealed = await RunPathQuery(pair, new AStarPathRequest(
            start, end, RequestFlags, 0.5f, layer, mask, CancellationToken.None));
        Assert.That(resealed.Result, Is.EqualTo(PathResult.NoPath));
        await server.WaitAssertion(() =>
        {
            var comp = entMan.GetComponent<GridPathfindingComponent>(gridUid);
            Assert.That(comp.NativeGraph, Is.SameAs(graphBefore));
            Assert.That(pathSys.NativeFallbacks, Is.EqualTo(0));
        });

        await SetModeAndResetCounters(pair, 1);
        var shadowSealed = await RunPathQuery(pair, new AStarPathRequest(
            start, end, RequestFlags, 0.5f, layer, mask, CancellationToken.None));
        Assert.That(shadowSealed.Result, Is.EqualTo(PathResult.NoPath));
        await server.WaitAssertion(() =>
        {
            Assert.That(pathSys.NativeShadowChecks, Is.GreaterThan(0));
            Assert.That(pathSys.NativeShadowMismatches, Is.EqualTo(0));
            Assert.That(pathSys.NativeFallbacks, Is.EqualTo(0));
        });

        await SetModeAndResetCounters(pair, 0);
        var baselineSealed = await RunPathQuery(pair, new AStarPathRequest(
            start, end, RequestFlags, 0.5f, layer, mask, CancellationToken.None));
        Assert.That(baselineSealed.Result, Is.EqualTo(PathResult.NoPath));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TestLateDockingPortalRefreshesBothGraphs()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var maps = server.System<SharedMapSystem>();
        var paths = server.System<PathfindingSystem>();
        var (station, grid) = await CreateTiledGrid(pair, 7, 1);
        var left = TileCenter(station, 2, 0);
        var right = TileCenter(station, 4, 0);
        Task<PathResultEvent> Query() => RunPathQuery(pair, new AStarPathRequest(
            left, right, RequestFlags, 0f, PathfindingSystem.PathfindingCollisionLayer,
            PathfindingSystem.PathfindingCollisionMask, CancellationToken.None));

        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(GoobCVars.DisablePathfinding, false);
            server.CfgMan.SetCVar(PathfindingNativeCVars.PathNative, 3);
            entMan.SpawnAtPosition("WallSolid", TileCenter(station, 3, 0));
        });
        await WaitGridSettle(pair);
        Assert.That((await Query()).Result, Is.EqualTo(PathResult.NoPath));

        // Start the station's update cooldown first. Its portal cannot link until the new
        // shuttle builds its own navmesh, after the station's flat graph is already current.
        await server.WaitAssertion(() => maps.SetTile(station, grid, new Vector2i(7, 0), new Tile(1)));
        await server.WaitRunTicks(4);
        EntityUid shuttle = default;
        int first = -1, second = -1;
        await server.WaitAssertion(() =>
        {
            var other = maps.CreateGridEntity(entMan.GetComponent<TransformComponent>(station).MapID);
            shuttle = other.Owner;
            server.System<SharedTransformSystem>().SetWorldPosition(shuttle, new Vector2(12f, 0f));
            for (var x = 0; x < 3; x++)
                maps.SetTile(other, new Vector2i(x, 0), new Tile(1));
            Assert.That(paths.TryCreatePortal(left, TileCenter(shuttle, 0, 0), out first), Is.True);
            Assert.That(paths.TryCreatePortal(right, TileCenter(shuttle, 2, 0), out second), Is.True);
            paths.ResetNativeCounters();
        });
        await WaitGridSettle(pair);

        // The solver can only handle a single grid. A cross-grid request should not
        // allocate and pin a graph for the shuttle just to fall back immediately.
        var dock = TileCenter(shuttle, 0, 0);
        var across = await RunPathQuery(pair, new AStarPathRequest(
            dock, left, RequestFlags, 0f, PathfindingSystem.PathfindingCollisionLayer,
            PathfindingSystem.PathfindingCollisionMask, CancellationToken.None));
        await ValidateRouteAsync(pair, across, dock, left, 0f, true);
        await server.WaitAssertion(() =>
        {
            Assert.That(entMan.GetComponent<GridPathfindingComponent>(shuttle).NativeGraph, Is.Null);
            paths.ResetNativeCounters();
        });

        var detour = await Query();
        await ValidateRouteAsync(pair, detour, left, right, 0f, true);
        Assert.That(detour.Path.Exists(poly => poly.GraphUid == shuttle), Is.True);
        await server.WaitAssertion(() =>
        {
            Assert.That(paths.NativeFallbacks, Is.Positive);
            Assert.That(paths.RemovePortal(first), Is.True);
            Assert.That(paths.RemovePortal(second), Is.True);
            entMan.DeleteEntity(shuttle);
            paths.ResetNativeCounters();
        });

        // Grid shutdown must remove the cross-grid flag before the station's next rebuild.
        Assert.That((await Query()).Result, Is.EqualTo(PathResult.NoPath));
        await server.WaitAssertion(() =>
        {
            Assert.That(paths.NativeFallbacks, Is.Zero);
            Assert.That(paths.CSharpSoAAStarRuns, Is.Positive);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TestGracefulFallbackOnMissingLibraryAndSentinel()
    {
        var libPath = RequirePathCoreLib();
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapSys = server.System<SharedMapSystem>();
        var pathSys = server.System<PathfindingSystem>();

        const int width = 12;
        const int height = 3;
        var (gridUid, gridComp) = await CreateTiledGrid(pair, width, height);

        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(GoobCVars.DisablePathfinding, false);
            server.CfgMan.SetCVar(PathfindingNativeCVars.PathNativeLib, libPath);
            server.CfgMan.SetCVar(PathfindingNativeCVars.PathNative, 0);
            pathSys.ResetNativeForTests();

            for (var x = 0; x < width; x++)
            {
                entMan.SpawnAtPosition("WallSolid", mapSys.GridTileToLocal(gridUid, gridComp, new Vector2i(x, 0)));
                entMan.SpawnAtPosition("WallSolid", mapSys.GridTileToLocal(gridUid, gridComp, new Vector2i(x, height - 1)));
            }
            for (var y = 1; y < height - 1; y++)
            {
                entMan.SpawnAtPosition("WallSolid", mapSys.GridTileToLocal(gridUid, gridComp, new Vector2i(0, y)));
                entMan.SpawnAtPosition("WallSolid", mapSys.GridTileToLocal(gridUid, gridComp, new Vector2i(width - 1, y)));
            }
        });

        await WaitGridSettle(pair);

        var start = TileCenter(gridUid, 2, 1);
        var end = TileCenter(gridUid, 9, 1);
        var layer = PathfindingSystem.PathfindingCollisionLayer;
        var mask = PathfindingSystem.PathfindingCollisionMask;

        await SetModeAndResetCounters(pair, 2);
        var warm = await RunPathQuery(pair, new AStarPathRequest(
            start, end, RequestFlags, 0.5f, layer, mask, CancellationToken.None));
        Assert.That(warm.Result, Is.EqualTo(PathResult.Path));
        await ValidateRouteAsync(pair, warm, start, end, 0.5f, true);
        await server.WaitAssertion(() =>
        {
            Assert.That(pathSys.NativeAStarRuns, Is.GreaterThan(0));
            Assert.That(pathSys.NativeFallbacks, Is.EqualTo(0));
        });

        // Utility operators chase entities. The target's local zero must resolve to its grid tile.
        EntityUid target = default;
        await server.WaitAssertion(() =>
        {
            target = entMan.SpawnAttachedTo(null, end);
            pathSys.ResetNativeCounters();
        });
        var chase = await RunPathQuery(pair, new AStarPathRequest(
            start, new EntityCoordinates(target, Vector2.Zero), RequestFlags, 1.6f, layer, mask, CancellationToken.None));
        await ValidateRouteAsync(pair, chase, start, end, 1.6f, true);
        await server.WaitAssertion(() =>
        {
            Assert.That(pathSys.NativeAStarRuns, Is.GreaterThan(0));
            Assert.That(pathSys.NativeFallbacks, Is.Zero);
        });

        // Invalid library path falls back to baseline cleanly.
        var pathLog = server.ResolveDependency<ILogManager>().GetSawmill("system.pathfinding");
        var oldLogLevel = pathLog.Level;
        try
        {
            await server.WaitAssertion(() => pathLog.Level = LogLevel.Fatal);
            await server.WaitAssertion(() =>
            {
                pathSys.ResetNativeCounters();
                server.CfgMan.SetCVar(PathfindingNativeCVars.PathNativeLib, "/nonexistent/libpath_core_missing.dylib");
            });

            var missingLib = await RunPathQuery(pair, new AStarPathRequest(
                start, end, RequestFlags, 0.5f, layer, mask, CancellationToken.None));
            Assert.That(missingLib.Result, Is.EqualTo(PathResult.Path));
            await ValidateRouteAsync(pair, missingLib, start, end, 0.5f, true);
        }
        finally
        {
            await server.WaitAssertion(() => pathLog.Level = oldLogLevel);
        }

        await server.WaitAssertion(() =>
        {
            Assert.That(pathSys.NativeFallbacks, Is.GreaterThan(0));
            Assert.That(pathSys.NativeAStarRuns, Is.EqualTo(0));
        });

        // Restore valid library.
        await server.WaitAssertion(() =>
        {
            pathSys.ResetNativeCounters();
            server.CfgMan.SetCVar(PathfindingNativeCVars.PathNativeLib, libPath);
        });

        var restored = await RunPathQuery(pair, new AStarPathRequest(
            start, end, RequestFlags, 0.5f, layer, mask, CancellationToken.None));
        Assert.That(restored.Result, Is.EqualTo(PathResult.Path));
        await server.WaitAssertion(() =>
        {
            Assert.That(pathSys.NativeAStarRuns, Is.GreaterThan(0));
            Assert.That(pathSys.NativeFallbacks, Is.EqualTo(0));
        });

        // Sentinel flag on start node triggers STATUS_FALLBACK and baseline fallback.
        int sentinelNodeId = -1;
        await server.WaitAssertion(() =>
        {
            var comp = entMan.GetComponent<GridPathfindingComponent>(gridUid);
            var graph = comp.NativeGraph;
            Assert.That(graph, Is.Not.Null);
            var startPoly = pathSys.GetPoly(start);
            Assert.That(startPoly, Is.Not.Null);
            sentinelNodeId = startPoly!.NativeNodeId;
            Assert.That(sentinelNodeId, Is.GreaterThanOrEqualTo(0));
            graph!.NodeFlags[sentinelNodeId] |= PathNativeConstants.NativeFlagOverflow;
            pathSys.ResetNativeCounters();
        });

        var sentinelFallback = await RunPathQuery(pair, new AStarPathRequest(
            start, end, RequestFlags, 0.5f, layer, mask, CancellationToken.None));
        Assert.That(sentinelFallback.Result, Is.EqualTo(PathResult.Path));
        await ValidateRouteAsync(pair, sentinelFallback, start, end, 0.5f, true);
        await server.WaitAssertion(() =>
        {
            Assert.That(pathSys.NativeFallbacks, Is.GreaterThan(0));
        });

        await server.WaitAssertion(() =>
        {
            var comp = entMan.GetComponent<GridPathfindingComponent>(gridUid);
            var graph = comp.NativeGraph;
            Assert.That(graph, Is.Not.Null);
            graph!.NodeFlags[sentinelNodeId] &= unchecked((ushort) ~PathNativeConstants.NativeFlagOverflow);
            pathSys.ResetNativeCounters();
        });

        var afterClear = await RunPathQuery(pair, new AStarPathRequest(
            start, end, RequestFlags, 0.5f, layer, mask, CancellationToken.None));
        Assert.That(afterClear.Result, Is.EqualTo(PathResult.Path));
        await server.WaitAssertion(() =>
        {
            Assert.That(pathSys.NativeFallbacks, Is.EqualTo(0));
            Assert.That(pathSys.NativeAStarRuns, Is.GreaterThan(0));
        });

        // A trapped export returns zero (STATUS_PATH) without touching the previous output.
        // Force a different destination so a stale result is also visible in the route.
        try
        {
            var closer = TileCenter(gridUid, 5, 1);
            await server.WaitAssertion(() =>
            {
                pathLog.Level = LogLevel.Fatal;
                pathSys.ResetNativeCounters();
                pathSys.SetNativeForTests((ref RawPathArgs _) => 0, (ref RawPathArgs _) => 0, () => 1);
            });
            var trapped = await RunPathQuery(pair, new AStarPathRequest(
                start, closer, RequestFlags, 0.5f, layer, mask, CancellationToken.None));
            await ValidateRouteAsync(pair, trapped, start, closer, 0.5f, true);
            await server.WaitAssertion(() =>
            {
                Assert.That(pathSys.NativeFallbacks, Is.GreaterThan(0));
                Assert.That(pathSys.NativeAStarRuns, Is.Zero);
            });

            // Plausible length and success code, but the A* shortcut is not in the
            // current search tree and the BFS destination is outside the graph.
            static int BadRoute(ref RawPathArgs args)
            {
                var last = args.EndNode >= 0 ? args.EndNode : (int) args.NodeCount;
                Marshal.WriteInt32((nint) args.OutCountsPtr, 0, 2);
                Marshal.WriteInt32((nint) args.OutCountsPtr, 3 * sizeof(int), last);
                Marshal.WriteInt32((nint) args.OutRoutePtr, 0, args.StartNode);
                Marshal.WriteInt32((nint) args.OutRoutePtr, sizeof(int), last);
                Marshal.WriteInt32((nint) args.StampPtr, args.StartNode * sizeof(int), args.CurrentStamp);
                Marshal.WriteInt32((nint) args.CameFromPtr, args.StartNode * sizeof(int), -1);
                return PathNativeConstants.StatusPath;
            }

            await server.WaitAssertion(() =>
            {
                pathSys.ResetNativeCounters();
                pathSys.SetNativeForTests(BadRoute, BadRoute);
            });
            var invalidAStar = await RunPathQuery(pair, new AStarPathRequest(
                start, end, RequestFlags, 0.5f, layer, mask, CancellationToken.None));
            await ValidateRouteAsync(pair, invalidAStar, start, end, 0.5f, true);
            var invalidBfs = await RunPathQuery(pair, new BFSPathRequest(
                20f, 40, start, RequestFlags, layer, mask, CancellationToken.None));
            await ValidateRouteAsync(pair, invalidBfs, start, null, 0f, false);
            await server.WaitAssertion(() =>
            {
                Assert.That(pathSys.NativeFallbacks, Is.EqualTo(2));
                Assert.That(pathSys.NativeAStarRuns + pathSys.NativeBfsRuns, Is.Zero);
            });
        }
        finally
        {
            await server.WaitAssertion(() =>
            {
                pathLog.Level = oldLogLevel;
                pathSys.ResetNativeForTests();
                server.CfgMan.SetCVar(PathfindingNativeCVars.PathNative, 0);
            });
        }

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TestRuntimeModeToggleDisposesAndRebuildsNativeGraph()
    {
        var libPath = RequirePathCoreLib();
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapSys = server.System<SharedMapSystem>();
        var pathSys = server.System<PathfindingSystem>();

        const int width = 14;
        const int height = 3;
        var (gridUid, gridComp) = await CreateTiledGrid(pair, width, height);

        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(GoobCVars.DisablePathfinding, false);
            server.CfgMan.SetCVar(PathfindingNativeCVars.PathNativeLib, libPath);
            server.CfgMan.SetCVar(PathfindingNativeCVars.PathNative, 0);
            pathSys.ResetNativeForTests();

            for (var x = 0; x < width; x++)
            {
                entMan.SpawnAtPosition("WallSolid", mapSys.GridTileToLocal(gridUid, gridComp, new Vector2i(x, 0)));
                entMan.SpawnAtPosition("WallSolid", mapSys.GridTileToLocal(gridUid, gridComp, new Vector2i(x, height - 1)));
            }
            for (var y = 1; y < height - 1; y++)
            {
                entMan.SpawnAtPosition("WallSolid", mapSys.GridTileToLocal(gridUid, gridComp, new Vector2i(0, y)));
                entMan.SpawnAtPosition("WallSolid", mapSys.GridTileToLocal(gridUid, gridComp, new Vector2i(width - 1, y)));
            }
        });

        await WaitGridSettle(pair);

        var start = TileCenter(gridUid, 2, 1);
        var end = TileCenter(gridUid, 11, 1);
        var layer = PathfindingSystem.PathfindingCollisionLayer;
        var mask = PathfindingSystem.PathfindingCollisionMask;

        async Task<PathResultEvent> QueryInMode(int mode)
        {
            await SetModeAndResetCounters(pair, mode);
            var result = await RunPathQuery(pair, new AStarPathRequest(
                start, end, RequestFlags, 0.5f, layer, mask, CancellationToken.None));
            Assert.That(result.Result, Is.EqualTo(PathResult.Path));
            await ValidateRouteAsync(pair, result, start, end, 0.5f, true);
            return result;
        }

        await QueryInMode(0);
        await server.WaitAssertion(() =>
        {
            var comp = entMan.GetComponent<GridPathfindingComponent>(gridUid);
            Assert.That(comp.NativeGraph, Is.Null);
            Assert.That(pathSys.NativeScratchCount, Is.Zero);
            var startPoly = pathSys.GetPoly(start);
            Assert.That(startPoly, Is.Not.Null);
            Assert.That(startPoly!.NativeNodeId, Is.EqualTo(-1));
            Assert.That(pathSys.NativeAStarRuns, Is.EqualTo(0));
        });

        await QueryInMode(2);
        await server.WaitAssertion(() =>
        {
            var comp = entMan.GetComponent<GridPathfindingComponent>(gridUid);
            Assert.That(comp.NativeGraph, Is.Not.Null);
            Assert.That(pathSys.NativeScratchCount, Is.GreaterThan(0));
            var startPoly = pathSys.GetPoly(start);
            Assert.That(startPoly, Is.Not.Null);
            Assert.That(startPoly!.NativeNodeId, Is.GreaterThanOrEqualTo(0));
            Assert.That(pathSys.NativeAStarRuns, Is.GreaterThan(0));
            Assert.That(pathSys.NativeFallbacks, Is.EqualTo(0));
        });

        // Toggle back to 0: NativeGraph must be disposed and node ids cleared.
        await QueryInMode(0);
        await server.WaitAssertion(() =>
        {
            var comp = entMan.GetComponent<GridPathfindingComponent>(gridUid);
            Assert.That(comp.NativeGraph, Is.Null);
            Assert.That(pathSys.NativeScratchCount, Is.Zero);
            var startPoly = pathSys.GetPoly(start);
            Assert.That(startPoly, Is.Not.Null);
            Assert.That(startPoly!.NativeNodeId, Is.EqualTo(-1));
            Assert.That(pathSys.NativeAStarRuns, Is.EqualTo(0));
            Assert.That(pathSys.CSharpSoAAStarRuns, Is.EqualTo(0));
        });

        await QueryInMode(3);
        GridNativeGraph? graphMode3 = null;
        await server.WaitAssertion(() =>
        {
            var comp = entMan.GetComponent<GridPathfindingComponent>(gridUid);
            graphMode3 = comp.NativeGraph;
            Assert.That(graphMode3, Is.Not.Null);
            Assert.That(pathSys.CSharpSoAAStarRuns, Is.GreaterThan(0));
            Assert.That(pathSys.NativeFallbacks, Is.EqualTo(0));
        });

        await QueryInMode(1);
        await server.WaitAssertion(() =>
        {
            var comp = entMan.GetComponent<GridPathfindingComponent>(gridUid);
            Assert.That(comp.NativeGraph, Is.SameAs(graphMode3));
            Assert.That(pathSys.NativeShadowChecks, Is.GreaterThan(0));
            Assert.That(pathSys.NativeShadowMismatches, Is.EqualTo(0));
            Assert.That(pathSys.NativeFallbacks, Is.EqualTo(0));
        });

        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(PathfindingNativeCVars.PathNative, 0);
            var comp = entMan.GetComponent<GridPathfindingComponent>(gridUid);
            Assert.That(comp.NativeGraph, Is.Null);
            Assert.That(pathSys.NativeScratchCount, Is.Zero);
        });
        await pair.CleanReturnAsync();
    }
}
