// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Content.Server.Atmos;
using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Atmos.Piping.Unary.EntitySystems;
using Content.Shared._Pirate.ZLevels.Core.Components;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.Piping.Unary.Components;
using Content.Shared.CCVar;
using Content.Shared.Coordinates;
using Content.Shared.Damage.Components;
using Robust.Server.GameObjects;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Log;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests.Atmos;

[TestFixture]
public sealed class AtmosNativeTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: BaseStructure
  id: AtmosNativeDpWindow
  components:
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.5,-0.5,0.5,0.5""
        mask:
        - FullTileMask
        layer:
        - WallLayer
        density: 1000
  - type: Airtight
  - type: DeltaPressure
    minPressure: 250
    minPressureDelta: 150
    scalingType: Threshold
    baseDamage:
      types:
        Structural: 10
  - type: Damageable
";

    [Test]
    public void NativeGasValidationChecksExactlyOneFullRow()
    {
        // Pirate: keep neighboring rows invalid to catch a wrong slot or a read past the padding.
        const int stride = AtmosSoAFlags.GasStride;
        var moles = new float[3 * stride];
        Array.Fill(moles, float.NaN);
        var row = moles.AsSpan(stride, stride);
        row.Clear();
        row[0] = -0f;
        row[1] = float.MaxValue;
        row[2] = float.Epsilon;
        Assert.That(AtmosphereSystem.ValidGasOutput(moles, 300f, 1), Is.True);
        Assert.That(AtmosphereSystem.ValidGasOutput(moles, float.NaN, 1), Is.False);
        Assert.That(AtmosphereSystem.ValidGasOutput(moles, float.PositiveInfinity, 1), Is.False);

        foreach (var invalid in new[] { -1f, -float.Epsilon, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            for (var i = 0; i < stride; i++)
            {
                row[i] = invalid;
                Assert.That(AtmosphereSystem.ValidGasOutput(moles, 300f, 1), Is.False, $"Slot {i} accepted {invalid}");
                row[i] = 0f;
            }
        }
    }

    private static string RequireAtmosCoreLib()
    {
        var env = Environment.GetEnvironmentVariable("ATMOS_CORE_LIB");
        if (!string.IsNullOrWhiteSpace(env))
        {
            Assert.That(File.Exists(env), Is.True, $"ATMOS_CORE_LIB does not exist: {env}");
            return env;
        }

        var fileName = OperatingSystem.IsWindows() ? "atmos_core.dll"
            : OperatingSystem.IsMacOS() ? "libatmos_core.dylib" : "libatmos_core.so";
        var packaged = Path.Combine(AppContext.BaseDirectory, "native", fileName);
        if (File.Exists(packaged))
            return packaged;
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir != null; i++)
        {
            var candidate = Path.Combine(dir.FullName, "Tools", "native", "atmos-core", fileName);
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        var message = $"Could not locate {fileName}. Build the atmos core or set ATMOS_CORE_LIB.";
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CI")))
            Assert.Ignore(message);
        Assert.Fail(message);
        return string.Empty;
    }

    private sealed record ScenarioResult(
        float TotalMoles,
        float SamplePressureA,
        float SamplePressureB,
        float SampleTempA,
        float FireTemp,
        int HotspotCount,
        bool DpTakingDamage,
        float DpDamageTotal,
        long NativeRuns,
        long CSharpSoARuns,
        long Fallbacks);

    private static async Task<ScenarioResult> RunAtmosScenario(int mode, string libPath)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapSys = server.System<SharedMapSystem>();
        var atmosSys = server.System<AtmosphereSystem>();
        var rng = server.ResolveDependency<IRobustRandom>();

        EntityUid gridUid = default;
        EntityUid mapUid = default;
        EntityUid dpEnt = default;
        GridAtmosphereComponent gridAtmos = default!;
        GasTileOverlayComponent overlay = default!;
        MapGridComponent mapGrid = default!;
        TransformComponent xform = default!;

        await server.WaitAssertion(() =>
        {
            rng.SetSeed(42);
            server.CfgMan.SetCVar(CCVars.AtmosMaxProcessTime, 1000f);
            server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNativeLib, libPath);
            server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNative, 0);
            atmosSys.ResetNativeForTests();

            mapUid = mapSys.CreateMap(out var mapId);
            var grid = mapSys.CreateGridEntity(mapId);
            gridUid = grid.Owner;
            mapGrid = grid.Comp;
            gridAtmos = entMan.EnsureComponent<GridAtmosphereComponent>(gridUid);
            overlay = entMan.EnsureComponent<GasTileOverlayComponent>(gridUid);
            xform = entMan.GetComponent<TransformComponent>(gridUid);

            // Build a 12x7 enclosed grid:
            // - Outer perimeter walls around x=0..11, y=0..6 (except DP window at (3, 0) exposed to space at (3, -1)).
            // - Left chamber interior (x=1..6, y=1..5)
            // - Dividing DP window wall at x=7, y=1..5
            // - Right fire chamber interior (x=8..10, y=1..5)
            for (var x = 0; x < 12; x++)
            {
                for (var y = 0; y < 7; y++)
                    mapSys.SetTile(gridUid, mapGrid, new Vector2i(x, y), new Tile(1));
            }

            for (var x = 0; x < 12; x++)
            {
                if (x == 3)
                    dpEnt = entMan.SpawnAtPosition("AtmosNativeDpWindow", gridUid.ToCoordinates(x, 0));
                else
                    entMan.SpawnAtPosition("WallSolid", gridUid.ToCoordinates(x, 0));
                entMan.SpawnAtPosition("WallSolid", gridUid.ToCoordinates(x, 6));
            }
            for (var y = 1; y < 6; y++)
            {
                entMan.SpawnAtPosition("WallSolid", gridUid.ToCoordinates(0, y));
                entMan.SpawnAtPosition("WallSolid", gridUid.ToCoordinates(11, y));
                entMan.SpawnAtPosition("AtmosNativeDpWindow", gridUid.ToCoordinates(7, y));
            }
        });

        await server.WaitRunTicks(4);

        ScenarioResult result = default!;
        await server.WaitAssertion(() =>
        {
            var processEnt = new Entity<GridAtmosphereComponent, GasTileOverlayComponent, MapGridComponent, TransformComponent>(
                gridUid, gridAtmos, overlay, mapGrid, xform);
            var mapEnt = new Entity<MapAtmosphereComponent?>(mapUid, null);
            var gridEnt = new Entity<GridAtmosphereComponent?, GasTileOverlayComponent?>(gridUid, gridAtmos, overlay);

            // Run one revalidation pass so TileAtmosphere entries and adjacencies exist.
            atmosSys.RunProcessingFull(processEnt, mapEnt, atmosSys.AtmosTime);

            // Populate left chamber with pressurized air gradient (exercises Monstermos + LINDA + DeltaPressure).
            for (var x = 1; x <= 6; x++)
            {
                for (var y = 1; y <= 5; y++)
                {
                    var mix = atmosSys.GetTileMixture(gridEnt, mapEnt, new Vector2i(x, y), excite: true);
                    if (mix == null || mix.Immutable)
                        continue;
                    if (x <= 3)
                    {
                        mix.AdjustMoles(Gas.Nitrogen, 320f);
                        mix.AdjustMoles(Gas.Oxygen, 80f);
                        mix.Temperature = 360f;
                    }
                    else
                    {
                        mix.AdjustMoles(Gas.Nitrogen, 80f);
                        mix.AdjustMoles(Gas.Oxygen, 20f);
                        mix.Temperature = Atmospherics.T20C;
                    }
                }
            }

            // Populate fire chamber with plasma + oxygen and ignite (exercises reaction pre-filter + hotspot fast path).
            for (var x = 8; x <= 10; x++)
            {
                for (var y = 1; y <= 5; y++)
                {
                    var mix = atmosSys.GetTileMixture(gridEnt, mapEnt, new Vector2i(x, y), excite: true);
                    if (mix == null || mix.Immutable)
                        continue;
                    mix.AdjustMoles(Gas.Plasma, 60f);
                    mix.AdjustMoles(Gas.Oxygen, 80f);
                    mix.Temperature = 800f;
                }
            }
            atmosSys.HotspotExpose((gridUid, gridAtmos), new Vector2i(9, 3), 1000f, 50f);

            atmosSys.ResetNativeForTests();
            server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNative, mode);

            // Run 6 full atmosphere processing cycles.
            for (var i = 0; i < 6; i++)
                atmosSys.RunProcessingFull(processEnt, mapEnt, atmosSys.AtmosTime);

            var totalMoles = 0f;
            foreach (var tile in gridAtmos.Tiles.Values)
            {
                if (tile.Air is { Immutable: false } air)
                    totalMoles += air.TotalMoles;
            }

            var mixA = atmosSys.GetTileMixture(gridEnt, mapEnt, new Vector2i(2, 3));
            var mixB = atmosSys.GetTileMixture(gridEnt, mapEnt, new Vector2i(5, 3));
            var fireMix = atmosSys.GetTileMixture(gridEnt, mapEnt, new Vector2i(9, 3));
            var dpComp = entMan.GetComponent<DeltaPressureComponent>(dpEnt);
            var dmgComp = entMan.GetComponent<DamageableComponent>(dpEnt);

            result = new ScenarioResult(
                totalMoles,
                mixA?.Pressure ?? 0f,
                mixB?.Pressure ?? 0f,
                mixA?.Temperature ?? 0f,
                fireMix?.Temperature ?? 0f,
                gridAtmos.HotspotTiles.Count,
                dpComp.IsTakingDamage,
                dmgComp.TotalDamage.Float(),
                atmosSys.NativeLindaRuns + atmosSys.NativeMonstermosRuns + atmosSys.NativeDeltaPressureRuns,
                atmosSys.CSharpSoALindaRuns + atmosSys.CSharpSoAMonstermosRuns + atmosSys.CSharpSoADeltaPressureRuns,
                atmosSys.NativeFallbacks);

            server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNative, 0);
        });

        await pair.CleanReturnAsync();
        return result;
    }

    [Test]
    public async Task TestShadowParityOnBoxWithBreachAndFire()
    {
        var libPath = RequireAtmosCoreLib();
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapSys = server.System<MapSystem>();
        var atmosSys = server.System<AtmosphereSystem>();

        await server.WaitAssertion(() =>
        {
            server.ResolveDependency<IRobustRandom>().SetSeed(42);
            var opts = DeserializationOptions.Default with { InitializeMaps = true };
            Assert.That(entMan.System<MapLoaderSystem>().TryLoadMap(new ResPath("Maps/_Goobstation/box.yml"), out _, out _, opts), Is.True);
        });

        await server.WaitRunTicks(20);

        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(CCVars.AtmosMaxProcessTime, 1000f);
            atmosSys.ResetNativeForTests();
            server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNativeLib, libPath);
            server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNative, 1);

            GridAtmosphereComponent? mainAtmos = null;
            GasTileOverlayComponent? mainOverlay = null;
            MapGridComponent? mainGrid = null;
            TransformComponent? mainXform = null;
            EntityUid mainUid = default;
            var bestCount = -1;

            var q = entMan.EntityQueryEnumerator<GridAtmosphereComponent, GasTileOverlayComponent, MapGridComponent, TransformComponent>();
            while (q.MoveNext(out var uid, out var ga, out var ov, out var gr, out var xf))
            {
                if (ga.Tiles.Count > bestCount)
                {
                    bestCount = ga.Tiles.Count;
                    mainUid = uid;
                    mainAtmos = ga;
                    mainOverlay = ov;
                    mainGrid = gr;
                    mainXform = xf;
                }
            }

            Assert.That(mainAtmos, Is.Not.Null);
            var processEnt = new Entity<GridAtmosphereComponent, GasTileOverlayComponent, MapGridComponent, TransformComponent>(
                mainUid, mainAtmos!, mainOverlay!, mainGrid!, mainXform!);
            var mapEnt = new Entity<MapAtmosphereComponent?>(mainXform!.MapUid!.Value, null);
            var gridEnt = new Entity<GridAtmosphereComponent?, GasTileOverlayComponent?>(mainUid, mainAtmos, mainOverlay);

            // 1. Steady shadow cycles.
            for (var i = 0; i < 3; i++)
                atmosSys.RunProcessingFull(processEnt, mapEnt, atmosSys.AtmosTime);

            var checksBeforeStress = atmosSys.NativeShadowChecks;
            var comparedBeforeStress = atmosSys.LindaShadowComparedTiles;

            // 2. Inject a pressurized cluster + space breach + plasma fire on distinct tiles.
            var pressurized = mainAtmos!.Tiles.Values
                .Where(t => t.Air is { Immutable: false } && !t.Space && t.AdjacentBits == AtmosDirection.All)
                .OrderBy(t => t.GridIndices.X)
                .ThenBy(t => t.GridIndices.Y)
                .Take(12)
                .ToArray();
            foreach (var tile in pressurized)
            {
                var mix = atmosSys.GetTileMixture(gridEnt, mapEnt, tile.GridIndices, excite: true);
                if (mix != null && !mix.Immutable)
                {
                    mix.AdjustMoles(Gas.Nitrogen, 300f);
                    mix.AdjustMoles(Gas.Oxygen, 80f);
                    mix.Temperature = 420f;
                }
            }

            var spaceCoords = new HashSet<Vector2i>();
            foreach (var t in mainAtmos.Tiles.Values)
            {
                if (t.Space)
                    spaceCoords.Add(t.GridIndices);
            }

            var dirs = new[] { new Vector2i(0, 1), new Vector2i(0, -1), new Vector2i(1, 0), new Vector2i(-1, 0) };
            var breachTile = mainAtmos.Tiles.Values.FirstOrDefault(t =>
                t.Air is { Immutable: false }
                && !t.Space
                && dirs.Any(d => spaceCoords.Contains(t.GridIndices + d)));
            if (breachTile != null)
            {
                foreach (var anchored in mapSys.GetAnchoredEntities(mainUid, mainGrid!, breachTile.GridIndices).ToArray())
                {
                    if (entMan.HasComponent<AirtightComponent>(anchored))
                        entMan.DeleteEntity(anchored);
                }
                mapSys.SetTile(mainUid, mainGrid!, breachTile.GridIndices, Tile.Empty);
            }

            var fireTile = mainAtmos.Tiles.Values
                .Where(t => t.Air is { Immutable: false } && !t.Space && t.AdjacentBits == AtmosDirection.All)
                .OrderByDescending(t => t.GridIndices.X)
                .ThenByDescending(t => t.GridIndices.Y)
                .FirstOrDefault();
            if (fireTile != null)
            {
                var mix = atmosSys.GetTileMixture(gridEnt, mapEnt, fireTile.GridIndices, excite: true);
                if (mix != null && !mix.Immutable)
                {
                    mix.AdjustMoles(Gas.Plasma, 80f);
                    mix.AdjustMoles(Gas.Oxygen, 80f);
                    mix.Temperature = 900f;
                    atmosSys.HotspotExpose((mainUid, mainAtmos), fireTile.GridIndices, 1000f, 50f);
                }
            }

            for (var i = 0; i < 4; i++)
                atmosSys.RunProcessingFull(processEnt, mapEnt, atmosSys.AtmosTime);

            Assert.Multiple(() =>
            {
                Assert.That(atmosSys.FastAtmos, Is.False, "Shadow mode must preserve the baseline device path.");
                Assert.That(atmosSys.NativeShadowChecks, Is.GreaterThan(checksBeforeStress));
                Assert.That(atmosSys.LindaShadowComparedTiles, Is.GreaterThan(comparedBeforeStress),
                    "At least one LINDA batch must be compared after introducing the breach and fire.");
                Assert.That(atmosSys.NativeShadowMismatches, Is.EqualTo(0), $"Shadow mismatches detected (maxDiff={atmosSys.NativeShadowMaxDiff})");
                Assert.That(atmosSys.NativeFallbacks, Is.EqualTo(0), "Shadow mode should not fall back");
            });

            server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNative, 0);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TestCutoverAndCSharpSoAMatchBaseline()
    {
        var libPath = RequireAtmosCoreLib();
        var baseline = await RunAtmosScenario(0, libPath);
        var blood = await RunAtmosScenario(2, libPath);
        var csharpSoa = await RunAtmosScenario(3, libPath);

        Assert.Multiple(() =>
        {
            Assert.That(blood.Fallbacks, Is.EqualTo(0));
            Assert.That(blood.NativeRuns, Is.GreaterThan(0));
            Assert.That(csharpSoa.CSharpSoARuns, Is.GreaterThan(0));
            Assert.That(baseline.HotspotCount, Is.GreaterThan(0), "Scenario should keep active plasma fire");
            Assert.That(baseline.DpTakingDamage, Is.True, "Scenario should damage DeltaPressure window");

            Assert.That(blood.TotalMoles, Is.EqualTo(baseline.TotalMoles).Within(MathF.Max(1e-2f, MathF.Abs(baseline.TotalMoles) * 1e-4f)));
            Assert.That(blood.SamplePressureA, Is.EqualTo(baseline.SamplePressureA).Within(MathF.Max(1e-1f, MathF.Abs(baseline.SamplePressureA) * 1e-4f)));
            Assert.That(blood.SamplePressureB, Is.EqualTo(baseline.SamplePressureB).Within(MathF.Max(1e-1f, MathF.Abs(baseline.SamplePressureB) * 1e-4f)));
            Assert.That(blood.SampleTempA, Is.EqualTo(baseline.SampleTempA).Within(MathF.Max(1e-2f, MathF.Abs(baseline.SampleTempA) * 1e-4f)));
            Assert.That(blood.FireTemp, Is.EqualTo(baseline.FireTemp).Within(MathF.Max(1e-1f, MathF.Abs(baseline.FireTemp) * 1e-3f)));
            Assert.That(blood.HotspotCount, Is.EqualTo(baseline.HotspotCount));
            Assert.That(blood.DpTakingDamage, Is.EqualTo(baseline.DpTakingDamage));
            Assert.That(blood.DpDamageTotal, Is.EqualTo(baseline.DpDamageTotal).Within(1e-2f));

            Assert.That(csharpSoa.TotalMoles, Is.EqualTo(baseline.TotalMoles).Within(MathF.Max(1e-2f, MathF.Abs(baseline.TotalMoles) * 1e-4f)));
            Assert.That(csharpSoa.SamplePressureA, Is.EqualTo(baseline.SamplePressureA).Within(MathF.Max(1e-1f, MathF.Abs(baseline.SamplePressureA) * 1e-4f)));
            Assert.That(csharpSoa.SamplePressureB, Is.EqualTo(baseline.SamplePressureB).Within(MathF.Max(1e-1f, MathF.Abs(baseline.SamplePressureB) * 1e-4f)));
            Assert.That(csharpSoa.SampleTempA, Is.EqualTo(baseline.SampleTempA).Within(MathF.Max(1e-2f, MathF.Abs(baseline.SampleTempA) * 1e-4f)));
            Assert.That(csharpSoa.FireTemp, Is.EqualTo(baseline.FireTemp).Within(MathF.Max(1e-1f, MathF.Abs(baseline.FireTemp) * 1e-3f)));
            Assert.That(csharpSoa.HotspotCount, Is.EqualTo(baseline.HotspotCount));
            Assert.That(csharpSoa.DpTakingDamage, Is.EqualTo(baseline.DpTakingDamage));
            Assert.That(csharpSoa.DpDamageTotal, Is.EqualTo(baseline.DpDamageTotal).Within(1e-2f));
        });
    }

    // Pirate: a shaft must leave the native path available to unrelated grids.
    [Test]
    public async Task TestVerticalAirTransferOnlySkipsLinkedGrids()
    {
        var libPath = RequireAtmosCoreLib();
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var bottom = await pair.CreateTestMap();
        var top = await pair.CreateTestMap();
        var shuttle = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var maps = server.System<SharedMapSystem>();
            var atmos = server.System<AtmosphereSystem>();
            // RunProcessingStage uses the stopwatch started by the last real server tick.
            // Map setup time must not consume the budget for this direct stage call.
            server.CfgMan.SetCVar(CCVars.AtmosMaxProcessTime, float.MaxValue);
            server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNativeLib, libPath);
            server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNative, 2);
            atmos.ResetNativeForTests();

            var east = new Vector2i(1, 0);
            var north = new Vector2i(0, 1);
            maps.SetTile(bottom.Grid, east, bottom.Tile.Tile);
            maps.SetTile(bottom.Grid, north, bottom.Tile.Tile);
            var lower = em.EnsureComponent<CEZLinkedGridComponent>(bottom.Grid.Owner);
            var upper = em.EnsureComponent<CEZLinkedGridComponent>(top.Grid.Owner);
            upper.Depth = 1;
            lower.PeerGrids[1] = top.Grid.Owner;
            upper.PeerGrids[0] = bottom.Grid.Owner;

            void CheckGrid(Entity<MapGridComponent> grid, bool vertical)
            {
                var air = em.EnsureComponent<GridAtmosphereComponent>(grid.Owner);
                var overlay = em.EnsureComponent<GasTileOverlayComponent>(grid.Owner);
                var ent = new Entity<GridAtmosphereComponent, GasTileOverlayComponent, MapGridComponent, TransformComponent>(
                    grid.Owner, air, overlay, grid.Comp, em.GetComponent<TransformComponent>(grid.Owner));
                atmos.InvalidateTile(grid.Owner, Vector2i.Zero);
                atmos.InvalidateTile(grid.Owner, east);
                atmos.InvalidateTile(grid.Owner, north);
                Assert.That(atmos.RunProcessingStage(ent, AtmosphereProcessingState.Revalidate), Is.True);
                atmos.GetTileMixture(grid.Owner, null, Vector2i.Zero, excite: true);

                var skips = atmos.LindaZAtmosSkips;
                var runs = atmos.NativeLindaRuns;
                Assert.That(atmos.RunProcessingStage(ent, AtmosphereProcessingState.ActiveTiles), Is.True);
                Assert.That(atmos.LindaZAtmosSkips - skips, Is.EqualTo(vertical ? 1 : 0));
                Assert.That(atmos.NativeLindaRuns - runs, Is.EqualTo(vertical ? 0 : 1));
            }

            CheckGrid(top.Grid, true);
            CheckGrid(bottom.Grid, true);
            CheckGrid(shuttle.Grid, false);

            // Closing just one of two openings must keep both grids on the vertical solver.
            maps.SetTile(top.Grid, east, top.Tile.Tile);
            CheckGrid(top.Grid, true);
            maps.SetTile(top.Grid, north, top.Tile.Tile);
            CheckGrid(top.Grid, false);
            CheckGrid(bottom.Grid, false);
            Assert.That(atmos.NativeFallbacks, Is.Zero);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TestLiveModeSwitching()
    {
        var libPath = RequireAtmosCoreLib();
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapSys = server.System<SharedMapSystem>();
        var atmosSys = server.System<AtmosphereSystem>();

        EntityUid gridUid = default;
        EntityUid mapUid = default;
        GridAtmosphereComponent gridAtmos = default!;
        GasTileOverlayComponent overlay = default!;
        MapGridComponent mapGrid = default!;
        TransformComponent xform = default!;

        await server.WaitAssertion(() =>
        {
            mapUid = mapSys.CreateMap(out var mapId);
            var grid = mapSys.CreateGridEntity(mapId);
            gridUid = grid.Owner;
            mapGrid = grid.Comp;
            gridAtmos = entMan.EnsureComponent<GridAtmosphereComponent>(gridUid);
            overlay = entMan.EnsureComponent<GasTileOverlayComponent>(gridUid);
            xform = entMan.GetComponent<TransformComponent>(gridUid);
            for (var x = 0; x < 8; x++)
            {
                for (var y = 0; y < 3; y++)
                    mapSys.SetTile(gridUid, mapGrid, new Vector2i(x, y), new Tile(1));
            }
            for (var x = 0; x < 8; x++)
            {
                entMan.SpawnAtPosition("WallSolid", gridUid.ToCoordinates(x, 0));
                entMan.SpawnAtPosition("WallSolid", gridUid.ToCoordinates(x, 2));
            }
            entMan.SpawnAtPosition("WallSolid", gridUid.ToCoordinates(0, 1));
            entMan.SpawnAtPosition("WallSolid", gridUid.ToCoordinates(7, 1));
        });

        await server.WaitRunTicks(2);

        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(CCVars.AtmosMaxProcessTime, 1000f);
            server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNativeLib, libPath);
            atmosSys.ResetNativeForTests();

            var processEnt = new Entity<GridAtmosphereComponent, GasTileOverlayComponent, MapGridComponent, TransformComponent>(
                gridUid, gridAtmos, overlay, mapGrid, xform);
            var mapEnt = new Entity<MapAtmosphereComponent?>(mapUid, null);
            var gridEnt = new Entity<GridAtmosphereComponent?, GasTileOverlayComponent?>(gridUid, gridAtmos, overlay);

            atmosSys.RunProcessingFull(processEnt, mapEnt, atmosSys.AtmosTime);

            var left = atmosSys.GetTileMixture(gridEnt, mapEnt, new Vector2i(1, 1), excite: true)!;
            var right = atmosSys.GetTileMixture(gridEnt, mapEnt, new Vector2i(6, 1), excite: true)!;
            left.AdjustMoles(Gas.Nitrogen, 200f);
            left.Temperature = Atmospherics.T20C;
            right.Temperature = Atmospherics.T20C;

            int[] modes = { 0, 1, 2, 3, 0 };
            foreach (var mode in modes)
            {
                server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNative, mode);
                atmosSys.RunProcessingFull(processEnt, mapEnt, atmosSys.AtmosTime);
            }

            Assert.Multiple(() =>
            {
                Assert.That(atmosSys.NativeFallbacks, Is.EqualTo(0));
                Assert.That(atmosSys.NativeShadowMismatches, Is.EqualTo(0));
                Assert.That(right.TotalMoles, Is.GreaterThan(10f), "Gas should equalize across live mode switches");
            });
        });

        await pair.CleanReturnAsync();
    }

    [TestCase(0, 3)]
    [TestCase(3, 0)]
    public async Task TestPausedDamageAndLindaResumeAfterModeChange(int initialMode, int nextMode)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapSys = server.System<SharedMapSystem>();
        var atmosSys = server.System<AtmosphereSystem>();
        const int count = 64;
        var windows = new EntityUid[count];
        EntityUid gridUid = default;
        EntityUid mapUid = default;

        await server.WaitAssertion(() =>
        {
            mapUid = mapSys.CreateMap(out var mapId);
            var grid = mapSys.CreateGridEntity(mapId);
            gridUid = grid.Owner;
            // Register even the first window, before the grid reaches the automatic mass threshold.
            entMan.EnsureComponent<GridAtmosphereComponent>(gridUid);
            for (var x = 0; x < count + 2; x++)
            {
                for (var y = 0; y < 3; y++)
                    mapSys.SetTile(grid, new Vector2i(x, y), new Tile(1));
                entMan.SpawnAtPosition("WallSolid", gridUid.ToCoordinates(x, 2));
                if (x == 0 || x == count + 1)
                {
                    entMan.SpawnAtPosition("WallSolid", gridUid.ToCoordinates(x, 0));
                    entMan.SpawnAtPosition("WallSolid", gridUid.ToCoordinates(x, 1));
                }
                else
                    windows[x - 1] = entMan.SpawnAtPosition("AtmosNativeDpWindow", gridUid.ToCoordinates(x, 0));
            }
        });

        await server.WaitRunTicks(2);
        await server.WaitAssertion(() =>
        {
            var atmosphere = entMan.EnsureComponent<GridAtmosphereComponent>(gridUid);
            var overlay = entMan.EnsureComponent<GasTileOverlayComponent>(gridUid);
            var grid = new Entity<GridAtmosphereComponent?, GasTileOverlayComponent?>(gridUid, atmosphere, overlay);
            var process = new Entity<GridAtmosphereComponent, GasTileOverlayComponent, MapGridComponent, TransformComponent>(
                gridUid, atmosphere, overlay, entMan.GetComponent<MapGridComponent>(gridUid), entMan.GetComponent<TransformComponent>(gridUid));
            var map = new Entity<MapAtmosphereComponent?>(mapUid, null);
            server.CfgMan.SetCVar(CCVars.AtmosMaxProcessTime, 1000f);
            atmosSys.RunProcessingFull(process, map, atmosSys.AtmosTime);
            for (var x = 1; x <= count; x++)
            {
                var mix = atmosSys.GetTileMixture(grid, map, new Vector2i(x, 1), excite: true)!;
                mix.AdjustMoles(Gas.Nitrogen, 500f);
                mix.Temperature = Atmospherics.T20C;
            }

            float Damage(EntityUid uid) => entMan.GetComponent<DamageableComponent>(uid).TotalDamage.Float();
            Assert.That(atmosphere.DeltaPressureEntities.Select(entry => entry.Owner), Is.EquivalentTo(windows));
            var before = windows.Select(Damage).ToArray();
            server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNative, initialMode);
            // A zero budget deterministically yields between batches, without timing assumptions.
            server.CfgMan.SetCVar(CCVars.AtmosMaxProcessTime, 0f);
            server.CfgMan.SetCVar(CCVars.DeltaPressureParallelToProcessPerIteration, 50);
            bool StepDamage() => atmosSys.RunProcessingStage(process, AtmosphereProcessingState.DeltaPressure);
            Assert.That(StepDamage(), Is.False);
            Assert.That(atmosphere.DeltaPressureCursor, Is.EqualTo(50));

            // Remove two scanned windows. Neither tail entry may be moved behind the cursor.
            var removed = atmosphere.DeltaPressureEntities[0];
            var rejoined = atmosphere.DeltaPressureEntities[1];
            Assert.That(atmosSys.TryRemoveDeltaPressureEntity(gridUid, removed), Is.True);
            Assert.That(atmosSys.TryRemoveDeltaPressureEntity(gridUid, rejoined), Is.True);
            Assert.That(atmosSys.TryAddDeltaPressureEntity(gridUid, rejoined), Is.True);
            Assert.That(atmosphere.DeltaPressureCursor, Is.EqualTo(48));
            Assert.That(StepDamage(), Is.False);
            Assert.That(StepDamage(), Is.False);
            var damaged = windows.Where((uid, i) => Damage(uid) > before[i]).Count();
            Assert.That(damaged, Is.InRange(1, count - 1));

            // Simulate another damage handler removing a queued window during the damage phase.
            var pending = atmosphere.DeltaPressureDamageResults.First(result =>
                result.Ent.Owner != removed.Owner && result.Ent.Owner != rejoined.Owner);
            Assert.That(atmosSys.TryRemoveDeltaPressureEntity(gridUid, pending.Ent), Is.True);

            server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNative, nextMode);
            server.CfgMan.SetCVar(CCVars.AtmosMaxProcessTime, 1000f);
            Assert.That(StepDamage(), Is.True);
            for (var i = 0; i < count; i++)
            {
                var expected = windows[i] == removed.Owner || windows[i] == pending.Ent.Owner ? 0f : 10f;
                Assert.That(Damage(windows[i]) - before[i], Is.EqualTo(expected), $"Window {i}");
            }

            server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNative, 3);
            server.CfgMan.SetCVar(CCVars.AtmosMaxProcessTime, 0f);
            Assert.That(atmosSys.RunProcessingStage(process, AtmosphereProcessingState.ActiveTiles), Is.False);
            Assert.That(atmosphere.CurrentRunTiles, Is.Not.Empty);
            var runs = atmosSys.CSharpSoALindaRuns;
            server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNative, 0);
            server.CfgMan.SetCVar(CCVars.AtmosMaxProcessTime, 1000f);
            Assert.That(atmosSys.RunProcessingStage(process, AtmosphereProcessingState.ActiveTiles), Is.True);
            Assert.That(atmosSys.CSharpSoALindaRuns, Is.GreaterThan(runs));
            Assert.That(atmosphere.CurrentRunTiles, Is.Empty);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TestFastEmptySamplesPreserveThermalMerge()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var atmos = server.System<AtmosphereSystem>();
        var scrubber = server.System<GasVentScrubberSystem>();
        await server.WaitAssertion(() =>
        {
            var source = new GasMixture(100f) { Temperature = 400f };
            source.SetMoles(Gas.Nitrogen, 50f);
            var expected = new GasMixture(100f);
            var actual = new GasMixture(100f);
            var filter = new HashSet<Gas> { Gas.Plasma };
            server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNative, 0);
            Assert.That(scrubber.Scrub(1f, 50f, ScrubberPumpDirection.Scrubbing, filter, source, expected), Is.True);
            server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNative, 3);
            Assert.That(scrubber.Scrub(1f, 50f, ScrubberPumpDirection.Scrubbing, filter, source, actual), Is.True);
            Assert.That(actual.Temperature, Is.EqualTo(expected.Temperature));
            Assert.That(actual.TotalMoles, Is.Zero);
            Assert.That(source.TotalMoles, Is.EqualTo(50f));

            atmos.Merge(expected, source.RemoveRatio(0f));
            Assert.That(atmos.TransferRatio(source, actual, 0f), Is.Zero);
            Assert.That(actual.Temperature, Is.EqualTo(expected.Temperature));
            Assert.That(actual.TotalMoles, Is.Zero);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(AtmosphereProcessingState.TileEqualize, false)]
    [TestCase(AtmosphereProcessingState.TileEqualize, true)]
    [TestCase(AtmosphereProcessingState.ActiveTiles, true)]
    public async Task TestNativeBatchFailurePreservesStageQueue(AtmosphereProcessingState stage, bool corruptOutput)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapSys = server.System<SharedMapSystem>();
        var atmos = server.System<AtmosphereSystem>();
        const int count = 36;
        EntityUid gridUid = default;
        EntityUid mapUid = default;
        await server.WaitAssertion(() =>
        {
            mapUid = mapSys.CreateMap(out var mapId);
            var grid = mapSys.CreateGridEntity(mapId);
            gridUid = grid.Owner;
            entMan.EnsureComponent<GridAtmosphereComponent>(gridUid);
            for (var x = 0; x <= count + 1; x++)
            {
                for (var y = 0; y < 3; y++)
                    mapSys.SetTile(grid, new Vector2i(x, y), new Tile(1));
                entMan.SpawnAtPosition("WallSolid", gridUid.ToCoordinates(x, 0));
                entMan.SpawnAtPosition("WallSolid", gridUid.ToCoordinates(x, 2));
                if (x == 0 || x == count + 1)
                    entMan.SpawnAtPosition("WallSolid", gridUid.ToCoordinates(x, 1));
            }
        });
        await server.WaitRunTicks(2);
        await server.WaitAssertion(() =>
        {
            var atmosphere = entMan.EnsureComponent<GridAtmosphereComponent>(gridUid);
            var overlay = entMan.EnsureComponent<GasTileOverlayComponent>(gridUid);
            var grid = new Entity<GridAtmosphereComponent?, GasTileOverlayComponent?>(gridUid, atmosphere, overlay);
            var process = new Entity<GridAtmosphereComponent, GasTileOverlayComponent, MapGridComponent, TransformComponent>(
                gridUid, atmosphere, overlay, entMan.GetComponent<MapGridComponent>(gridUid), entMan.GetComponent<TransformComponent>(gridUid));
            var map = new Entity<MapAtmosphereComponent?>(mapUid, null);
            server.CfgMan.SetCVar(CCVars.AtmosMaxProcessTime, 1000f);
            atmos.RunProcessingFull(process, map, atmos.AtmosTime);
            var mixtures = new GasMixture[count];
            for (var x = 1; x <= count; x++)
            {
                var mix = atmos.GetTileMixture(grid, map, new Vector2i(x, 1), excite: true)!;
                mix.SetMoles(Gas.Nitrogen, x % 2 == 0 ? 10f : 20f);
                mix.Temperature = Atmospherics.T20C;
                mixtures[x - 1] = mix;
            }

            // Restore one tile to the live set during the call. It belongs to the next stage snapshot.
            var latePosition = new Vector2i(count, 1);
            var late = atmosphere.Tiles[latePosition];
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(AtmosphereSystem).GetMethod("RemoveActiveTile", flags)!.Invoke(atmos, [atmosphere, late, false]);
            Assert.That(atmosphere.ActiveTiles, Does.Not.Contain(late));
            var snapshot = atmosphere.ActiveTiles.ToArray();
            var linda = (LindaSoABuffers)typeof(AtmosphereSystem).GetField("_lindaBuffers", flags)!.GetValue(atmos)!;
            var zone = (MonstermosSoABuffers)typeof(AtmosphereSystem).GetField("_monstermosBuffers", flags)!.GetValue(atmos)!;
            atmos.ResetNativeForTests();
            server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNative, 2);
            atmos.SetNativeForTests(
                (ref RawDeltaPressureArgs _) => -1,
                (ref RawLindaArgs args) =>
                {
                    atmos.GetTileMixture(grid, map, latePosition, excite: true);
                    AtmosSoASolver.LindaStep(linda, (int)args.TileCount, (int)args.ActiveCount, (int)args.GroupCount,
                        (int)args.MaxGroups, (int)args.ReactionCount, args.FireCount, args.MonstermosEq != 0,
                        args.ExcitedGroups != 0, args.Superconduction != 0);
                    linda.Temp[0] = float.NaN;
                    return 0;
                },
                (ref RawMonstermosArgs args) =>
                {
                    atmos.GetTileMixture(grid, map, latePosition, excite: true);
                    if (!corruptOutput)
                        return -1;
                    AtmosSoASolver.EqualizeZone(zone, (int)args.TileCount);
                    zone.Temp[0] = float.NaN;
                    return 0;
                });

            var log = server.ResolveDependency<ILogManager>().GetSawmill("system.atmosphere");
            var level = log.Level;
            try
            {
                log.Level = LogLevel.Fatal;
                server.CfgMan.SetCVar(CCVars.AtmosMaxProcessTime, 0f);
                Assert.That(atmos.RunProcessingStage(process, stage), Is.False);
                Assert.That(atmos.NativeFallbacks, Is.EqualTo(1));
                Assert.That(atmosphere.CurrentRunTiles, Is.EqualTo(snapshot.Skip(31)));
                Assert.That(atmosphere.ActiveTiles, Does.Contain(late));
                server.CfgMan.SetCVar(CCVars.AtmosMaxProcessTime, 1000f);
                Assert.That(atmos.RunProcessingStage(process, stage), Is.True);
                Assert.That(atmosphere.CurrentRunTiles, Is.Empty);
                Assert.That(mixtures.All(mix => float.IsFinite(mix.Temperature)), Is.True);
                Assert.That(mixtures.Sum(mix => mix.GetMoles(Gas.Nitrogen)), Is.EqualTo(count * 15f).Within(0.01f));
            }
            finally
            {
                log.Level = level;
                atmos.ResetNativeForTests();
                server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNative, 0);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TestMissingLibraryAndNativeErrorFallback()
    {
        var libPath = RequireAtmosCoreLib();
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var entMan = server.ResolveDependency<IEntityManager>();
        var mapSys = server.System<SharedMapSystem>();
        var atmosSys = server.System<AtmosphereSystem>();

        EntityUid gridUid = default;
        EntityUid mapUid = default;
        GridAtmosphereComponent gridAtmos = default!;
        GasTileOverlayComponent overlay = default!;
        MapGridComponent mapGrid = default!;
        TransformComponent xform = default!;

        await server.WaitAssertion(() =>
        {
            mapUid = mapSys.CreateMap(out var mapId);
            var grid = mapSys.CreateGridEntity(mapId);
            gridUid = grid.Owner;
            mapGrid = grid.Comp;
            gridAtmos = entMan.EnsureComponent<GridAtmosphereComponent>(gridUid);
            overlay = entMan.EnsureComponent<GasTileOverlayComponent>(gridUid);
            xform = entMan.GetComponent<TransformComponent>(gridUid);
            for (var x = 0; x < 6; x++)
            {
                for (var y = 0; y < 3; y++)
                    mapSys.SetTile(gridUid, mapGrid, new Vector2i(x, y), new Tile(1));
            }
            for (var x = 0; x < 6; x++)
            {
                entMan.SpawnAtPosition("WallSolid", gridUid.ToCoordinates(x, 0));
                entMan.SpawnAtPosition("WallSolid", gridUid.ToCoordinates(x, 2));
            }
            entMan.SpawnAtPosition("WallSolid", gridUid.ToCoordinates(0, 1));
            entMan.SpawnAtPosition("WallSolid", gridUid.ToCoordinates(5, 1));
        });

        await server.WaitRunTicks(2);

        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(CCVars.AtmosMaxProcessTime, 1000f);
            var processEnt = new Entity<GridAtmosphereComponent, GasTileOverlayComponent, MapGridComponent, TransformComponent>(
                gridUid, gridAtmos, overlay, mapGrid, xform);
            var mapEnt = new Entity<MapAtmosphereComponent?>(mapUid, null);
            var gridEnt = new Entity<GridAtmosphereComponent?, GasTileOverlayComponent?>(gridUid, gridAtmos, overlay);
            atmosSys.RunProcessingFull(processEnt, mapEnt, atmosSys.AtmosTime);

            var left = atmosSys.GetTileMixture(gridEnt, mapEnt, new Vector2i(1, 1), excite: true)!;
            var right = atmosSys.GetTileMixture(gridEnt, mapEnt, new Vector2i(4, 1), excite: true)!;
            left.AdjustMoles(Gas.Nitrogen, 100f);
            left.Temperature = Atmospherics.T20C;
            right.Temperature = Atmospherics.T20C;

            var atmosLog = server.ResolveDependency<ILogManager>().GetSawmill("system.atmosphere");
            var oldLevel = atmosLog.Level;
            try
            {
                atmosLog.Level = LogLevel.Fatal;

                // 1. Missing library falls back cleanly to C# baseline.
                atmosSys.ResetNativeForTests();
                server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNativeLib, "/nonexistent/libatmos_core_missing.dylib");
                server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNative, 2);
                atmosSys.RunProcessingFull(processEnt, mapEnt, atmosSys.AtmosTime);
                Assert.That(atmosSys.NativeFallbacks, Is.GreaterThan(0));
                Assert.That(atmosSys.FastAtmos, Is.False);
                Assert.That(right.TotalMoles, Is.GreaterThan(0f));

                // 2. Native error (-1) falls back same-tick cleanly.
                atmosSys.ResetNativeForTests();
                atmosSys.SetNativeForTests(
                    (ref RawDeltaPressureArgs _) => -1,
                    (ref RawLindaArgs _) => -1,
                    (ref RawMonstermosArgs _) => -1);
                atmosSys.GetTileMixture(gridEnt, mapEnt, new Vector2i(1, 1), excite: true);
                left.AdjustMoles(Gas.Oxygen, 50f);
                atmosSys.RunProcessingFull(processEnt, mapEnt, atmosSys.AtmosTime);
                Assert.That(atmosSys.NativeFallbacks, Is.GreaterThan(0));
                Assert.That(right.GetMoles(Gas.Oxygen), Is.GreaterThan(0f));
            }
            finally
            {
                atmosLog.Level = oldLevel;
            }

            // 3. Resetting to valid lib reloads and runs native cutover cleanly.
            atmosSys.ResetNativeForTests();
            server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNativeLib, libPath);
            atmosSys.GetTileMixture(gridEnt, mapEnt, new Vector2i(1, 1), excite: true);
            left.AdjustMoles(Gas.Nitrogen, 80f);
            atmosSys.RunProcessingFull(processEnt, mapEnt, atmosSys.AtmosTime);
            Assert.Multiple(() =>
            {
                Assert.That(atmosSys.NativeFallbacks, Is.EqualTo(0));
                Assert.That(atmosSys.NativeLindaRuns + atmosSys.NativeMonstermosRuns + atmosSys.NativeDeltaPressureRuns, Is.GreaterThan(0));
            });

            server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNativeLib, libPath + ".missing");
            Assert.That(atmosSys.NativeAvailable, Is.False);
            Assert.That(atmosSys.FastAtmos, Is.False);
            server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNativeLib, libPath);
            atmosSys.GetTileMixture(gridEnt, mapEnt, new Vector2i(1, 1), excite: true);
            atmosSys.RunProcessingFull(processEnt, mapEnt, atmosSys.AtmosTime);
            Assert.That(atmosSys.NativeAvailable, Is.True);

            server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNative, 0);
        });

        await pair.CleanReturnAsync();
    }
}
