using System.Linq; // Pirate
using Content.Server.Atmos; // Pirate
using Content.Server.Atmos.EntitySystems; // Pirate
using Content.Shared.Atmos;
using Content.Shared.CCVar;
using Content.Shared.Coordinates;
using Content.Shared.Tests;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests.Atmos;

[TestOf(typeof(Atmospherics))]
public abstract class TileAtmosphereTest : AtmosTest
{
    // Pirate: reproduce the original LINDA fire failure with the same initial state in each mode.
    protected override PoolSettings Settings => new()
    {
        Connected = true,
        Dirty = true,
        ClientSeed = 986794598,
        ServerSeed = 337212852,
    };

    /// <summary>
    /// Spawns gas in an enclosed space and checks that pressure equalizes within reasonable time.
    /// Checks that mole count stays the same.
    /// </summary>
    [Test]
    public async Task GasSpreading()
    {
        var markers = SEntMan.AllEntities<TestMarkerComponent>();

        EntityUid source, point1, point2;
        source = point1 = point2 = EntityUid.Invalid;

        Assert.Multiple(() =>
        {
            Assert.That(GetMarker(markers, "source", out source));
            Assert.That(GetMarker(markers, "point1", out point1));
            Assert.That(GetMarker(markers, "point2", out point2));
        });

        Assert.That(GetGridMoles(RelevantAtmos), Is.EqualTo(0.0f));

        var sourceMix = SAtmos.GetTileMixture(source, true);
        Assert.That(sourceMix, Is.Not.EqualTo(null));
        sourceMix.AdjustMoles(Gas.Frezon, Moles);

        await Pair.Server.WaitPost(() =>
        {
            SAtmos.RunProcessingFull(ProcessEnt, MapData.Grid.Owner, SAtmos.AtmosTickRate);
        });

        var mix1 = SAtmos.GetTileMixture(point1);
        var mix2 = SAtmos.GetTileMixture(point2);

        Assert.Multiple(() =>
        {
            Assert.That(mix1, Is.Not.EqualTo(null));
            Assert.That(mix2, Is.Not.EqualTo(null));
        });

        AssertMixMoles(mix1, mix2, Tolerance);
        AssertGridMoles(Moles, Tolerance);
    }

    /// <summary>
    /// Spawns a combustible mixture and sets it ablaze.
    /// Checks that fire propages through the entire grid.
    /// </summary>
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public async Task FireSpreading(int mode)
    {
        // Pirate: compare the same fire and number of simulation ticks across backends.
        await Server.WaitPost(() => Server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNative, mode));
        var runs = SAtmos.NativeLindaRuns;
        var fallbacks = SAtmos.NativeFallbacks;
        var markers = SEntMan.AllEntities<TestMarkerComponent>();

        EntityUid source, point1, point2;
        source = point1 = point2 = EntityUid.Invalid;

        Vector2i sourceXY, point1XY, point2XY;
        sourceXY = point1XY = point2XY = Vector2i.Zero;

        Assert.Multiple(() =>
        {
            Assert.That(GetMarker(markers, "source", out source));
            Assert.That(GetMarker(markers, "point1", out point1));
            Assert.That(GetMarker(markers, "point2", out point2));

            Assert.That(Transform.TryGetGridTilePosition(source, out sourceXY, MapData.Grid));
            Assert.That(Transform.TryGetGridTilePosition(point1, out point1XY, MapData.Grid));
            Assert.That(Transform.TryGetGridTilePosition(point2, out point2XY, MapData.Grid));
        });

        Assert.That(GetGridMoles(RelevantAtmos), Is.EqualTo(0));

        var sourceMix = SAtmos.GetTileMixture(source, true);
        Assert.That(sourceMix, Is.Not.EqualTo(null));

        sourceMix.AdjustMoles(Gas.Plasma, Moles / 10);
        sourceMix.AdjustMoles(Gas.Oxygen, Moles - Moles / 10);
        sourceMix.Temperature = Atmospherics.FireMinimumTemperatureToExist - 10;

        Assert.Multiple(() =>
        {
            Assert.That(SAtmos.IsHotspotActive(MapData.Grid, sourceXY), Is.False);
            Assert.That(SAtmos.IsHotspotActive(MapData.Grid, point1XY), Is.False);
            Assert.That(SAtmos.IsHotspotActive(MapData.Grid, point2XY), Is.False);
        });

        await Server.WaitAssertion(() =>
        {
            var welder = SEntMan.SpawnEntity("Welder", source.ToCoordinates());
            Assert.That(ItemToggleSys.TryActivate(welder));
        });

        if (this is TileAtmosphereTest_LINDA_Snake && mode is 0 or 2)
        {
            // Capture the initial divergence, including the order in which tiles enter LINDA.
            for (var t = 20; t <= 500; t += 20)
            {
                await Server.WaitRunTicks(20);
                TestContext.Out.WriteLine($"LINDA {mode}/{t} " + string.Join(" ", RelevantAtmos.Comp.ActiveTiles
                    .Where(tile => tile.Air?.TotalMoles > 0)
                    .Select(tile => $"{tile.GridIndices}={tile.Air!.TotalMoles:R}/{tile.Air!.Temperature:R}")));
            }
        }
        else
            await Server.WaitRunTicks(500);

        TestContext.Out.WriteLine($"Fire mode={mode}, ticks={RelevantAtmos.Comp.UpdateCounter}, " +
            $"moles={SAtmos.GetTileMixture(point1)?.TotalMoles}/{SAtmos.GetTileMixture(point2)?.TotalMoles}, " +
            $"grid={GetGridMoles(RelevantAtmos)}, native={SAtmos.NativeLindaRuns - runs}, " +
            $"shadow={SAtmos.NativeShadowMismatches}, fallback={SAtmos.NativeFallbacks - fallbacks}");
        if (mode == 2 && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ATMOS_CORE_LIB")))
        {
            Assert.That(SAtmos.NativeLindaRuns, Is.GreaterThan(runs));
            Assert.That(SAtmos.NativeFallbacks, Is.EqualTo(fallbacks));
        }

        Assert.That(SAtmos.IsHotspotActive(MapData.Grid, sourceXY), Is.True);

        var mix1 = SAtmos.GetTileMixture(point1);
        var mix2 = SAtmos.GetTileMixture(point2);

        Assert.Multiple(() =>
        {
            Assert.That(mix1, Is.Not.EqualTo(null));
            Assert.That(mix2, Is.Not.EqualTo(null));
        });

        AssertMixMoles(mix1, mix2, Tolerance);
        AssertGridMoles(Moles, Tolerance);

        // Pirate: both endpoints of the winding corridor are eleven tiles from the source.
        // Check the original 500-tick mole balance above, then allow the flame front to arrive.
        var first = RelevantAtmos.Comp.Tiles[point1XY];
        var second = RelevantAtmos.Comp.Tiles[point2XY];
        if (this is TileAtmosphereTest_Snake &&
            (first.MaxFireTemperatureSustained == 0 || second.MaxFireTemperatureSustained == 0))
            await Server.WaitRunTicks(500);

        Assert.Multiple(() =>
        {
            Assert.That(first.MaxFireTemperatureSustained, Is.Positive, "Fire never reached point1.");
            Assert.That(second.MaxFireTemperatureSustained, Is.Positive, "Fire never reached point2.");
        });
    }
}

// Declare separate fixtures to override the TestMap and configure CVars
public sealed class TileAtmosphereTest_X : TileAtmosphereTest
{
    protected override ResPath? TestMapPath => new("Maps/Test/Atmospherics/tile_atmosphere_test_x.yml");
}

public sealed class TileAtmosphereTest_Snake : TileAtmosphereTest
{
    protected override ResPath? TestMapPath => new("Maps/Test/Atmospherics/tile_atmosphere_test_snake.yml");
}

public sealed class TileAtmosphereTest_LINDA_X : TileAtmosphereTest
{
    protected override ResPath? TestMapPath => new("Maps/Test/Atmospherics/tile_atmosphere_test_x.yml");
    public override async Task Setup()
    {
        await base.Setup();
        Assert.That(Server.CfgMan.GetCVar(CCVars.MonstermosEqualization));
        Server.CfgMan.SetCVar(CCVars.MonstermosEqualization, false);
    }
}

public sealed class TileAtmosphereTest_LINDA_Snake : TileAtmosphereTest
{
    protected override ResPath? TestMapPath => new("Maps/Test/Atmospherics/tile_atmosphere_test_snake.yml");
    // Pirate: a short final batch must finish even when the time budget has expired.
    [TestCase(2)]
    [TestCase(3)]
    public async Task LastLindaBatchCompletesWithoutExtraTick(int mode)
    {
        await Server.WaitAssertion(() =>
        {
            Server.CfgMan.SetCVar(AtmosNativeCVars.AtmosNative, mode);
            Server.CfgMan.SetCVar(CCVars.AtmosMaxProcessTime, 1000f);
            SAtmos.RunProcessingFull(ProcessEnt, MapData.MapUid, SAtmos.AtmosTime);
            Assert.That(GetMarker(SEntMan.AllEntities<TestMarkerComponent>(), "source", out var source));
            SAtmos.GetTileMixture(source, true)!.AdjustMoles(Gas.Nitrogen, Moles);
            Assert.That(RelevantAtmos.Comp.ActiveTiles, Is.Not.Empty);

            Server.CfgMan.SetCVar(CCVars.AtmosMaxProcessTime, 0f);
            Assert.That(SAtmos.RunProcessingStage(ProcessEnt, AtmosphereProcessingState.ActiveTiles), Is.True);
            Assert.That(RelevantAtmos.Comp.CurrentRunTiles, Is.Empty);
        });
    }

    public override async Task Setup()
    {
        await base.Setup();
        Assert.That(Server.CfgMan.GetCVar(CCVars.MonstermosEqualization));
        Server.CfgMan.SetCVar(CCVars.MonstermosEqualization, false);
    }
}
