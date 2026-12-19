// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.Shuttles.Warp;
using Content.Shared._NF.Shuttles;
using Content.Shared.Shuttles.Systems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Shuttles.Warp;

/// <summary>
///     Checks that a hull's reachable radius follows the warp drive's state.
/// </summary>
[TestFixture]
[TestOf(typeof(WarpDriveGridComponent))]
[TestOf(typeof(SharedShuttleSystem))]
public sealed class WarpDriveRangeTest
{
    /// <summary>
    ///     The bluespace radius a hull gets from its drives, matching ftldrive.yml.
    /// </summary>
    private const float BluespaceRange = 512f;

    private const float WarpRange = 20_000f;

    [Test]
    public async Task IdleWarpDriveDoesNotExtendRange()
    {
        await RunRangeTest((Active: false, Expected: BluespaceRange));
    }

    [Test]
    public async Task EngagedWarpDriveOverridesRange()
    {
        await RunRangeTest((Active: true, Expected: WarpRange));
    }

    [Test]
    public async Task WarpShutdownRestoresBluespaceRange()
    {
        await RunRangeTest(
            (Active: true, Expected: WarpRange),
            (Active: false, Expected: BluespaceRange));
    }

    /// <summary>
    ///     A grid without a warp drive is untouched. Guards against the range hook applying to every
    ///     shuttle in the game.
    /// </summary>
    [Test]
    public Task GridWithoutWarpDriveIsUnaffected() => RunRangeTest();

    private static async Task RunRangeTest(params (bool Active, float Expected)[] steps)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var grid = map.Grid.Owner;
            var shuttle = server.System<SharedShuttleSystem>();
            var ftl = server.EntMan.GetComponent<FTLDriveComponent>(grid);
            ftl.Data = new FTLDriveData(BluespaceRange, true);
            Assert.That(shuttle.GetFTLRange(grid), Is.EqualTo(BluespaceRange));

            if (steps.Length == 0)
                return;

            var warp = server.EntMan.AddComponent<WarpDriveGridComponent>(grid);
            foreach (var (active, expected) in steps)
            {
                warp.Active = active;
                warp.Range = active ? WarpRange : 0f;
                Assert.That(shuttle.GetFTLRange(grid), Is.EqualTo(expected));
            }
        });
        await pair.CleanReturnAsync();
    }
}
