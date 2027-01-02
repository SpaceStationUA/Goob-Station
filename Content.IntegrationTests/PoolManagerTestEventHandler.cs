// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.CCVar;
using Content.Server.Atmos;
using Content.Server.NPC.Pathfinding;
using Content.Server.Power;
using Robust.Server.GameStates;
using Robust.Server.Physics;
using Robust.Shared;

namespace Content.IntegrationTests;

[SetUpFixture]
public sealed class PoolManagerTestEventHandler
{
    // This value is completely arbitrary.
    private static TimeSpan MaximumTotalTestingTimeLimit => TimeSpan.FromMinutes(45); // Pirate: expanded suite exceeds 30 minutes in CI.
    private static TimeSpan HardStopTimeLimit => MaximumTotalTestingTimeLimit.Add(TimeSpan.FromMinutes(1));

    [OneTimeSetUp]
    public void Setup()
    {
        PoolManager.Startup();

        // Pirate: only NUnit gets these defaults. Benchmarks and tools also use PoolManager.
        PoolManager.Instance.DefaultCvars.AddRange([
            (CVars.ThreadParallelCount.Name, Environment.GetEnvironmentVariable("PIRATE_TEST_POOL") ?? "1"),
            (CVars.NetPVS.Name, "true"),
            (PvsNativeCVars.NetPvsNative.Name, "2"),
            (PvsNativeCVars.NetPvsNativeWire.Name, "true"),
            (PhysicsNativeCVars.BroadphaseNative.Name, "2"),
            (PhysicsNativeCVars.SolverNative.Name, "2"),
            (AtmosNativeCVars.AtmosNative.Name, "2"),
            (PowerNativeCVars.PowerNative.Name, "2"),
            (GoobCVars.DisablePathfinding.Name, "false"),
            (PathfindingNativeCVars.PathNative.Name, "2"),
        ]);

        // If the tests seem to be stuck, we try to end it semi-nicely
        _ = Task.Delay(MaximumTotalTestingTimeLimit).ContinueWith(_ =>
        {
            // This can and probably will cause server/client pairs to shut down MID test, and will lead to really confusing test failures.
            TestContext.Error.WriteLine($"\n\n{nameof(PoolManagerTestEventHandler)}: ERROR: Tests are taking too long. Shutting down all tests. This may lead to weird failures/exceptions.\n\n");
            PoolManager.Shutdown();
        });

        // If ending it nicely doesn't work within a minute, we do something a bit meaner.
        _ = Task.Delay(HardStopTimeLimit).ContinueWith(_ =>
        {
            var deathReport = PoolManager.DeathReport();
            Environment.FailFast($"Tests took way too ;\n Death Report:\n{deathReport}");
        });
    }

    [OneTimeTearDown]
    public void TearDown()
    {
        PoolManager.Shutdown();
    }
}
