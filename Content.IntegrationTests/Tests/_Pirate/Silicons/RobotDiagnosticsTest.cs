// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Medical;
using Content.Server.Silicons.Borgs;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Power.EntitySystems;
using Content.Shared.PowerCell;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Silicons;

[TestFixture]
public sealed class RobotDiagnosticsTest
{
    [Test]
    public async Task BeaconDropsCoordinatesWhenCrewAndPowerReturn()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var borg = em.SpawnAttachedTo("PlayerBorgBattery", map.GridCoords);
            var system = server.System<BorgSystem>();
            var scanner = server.System<HealthAnalyzerSystem>();
            var minds = server.System<SharedMindSystem>();
            Assert.That(system.GetEmergencyBeacon(borg, 1, true)!.Value.InactiveBrain, Is.True);
            minds.TransferTo(minds.CreateMind(null).Owner, borg);
            Assert.That(system.GetEmergencyBeacon(borg, 1, true), Is.Null);
            Assert.That(scanner.GetRobotReading(borg)!.Value.ChargePercent, Is.GreaterThan(0));
            Assert.That(server.System<PowerCellSystem>().TryGetBatteryFromSlot(borg, out var cell), Is.True);
            server.System<SharedBatterySystem>().SetCharge(cell!.Value.Owner, 0);
            Assert.That(system.GetEmergencyBeacon(borg, 0, true), Is.Not.Null);
            Assert.That(scanner.GetRobotReading(borg)!.Value.ChargePercent, Is.Zero);
            var empty = em.SpawnAttachedTo("BorgChassisSelectable", map.GridCoords);
            Assert.That(scanner.GetRobotReading(empty)!.Value.ChargePercent, Is.Null);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task IpcUsesInternalBatteryAndRealRestartConditions()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var scanner = server.System<HealthAnalyzerSystem>();
            var human = server.EntMan.SpawnAttachedTo("MobHuman", map.GridCoords);
            var ipc = server.EntMan.SpawnAttachedTo("MobIPC", map.GridCoords);
            Assert.That(scanner.GetRobotReading(human), Is.Null);
            Assert.That(scanner.GetRobotReading(ipc)!.Value.ChargePercent, Is.Not.Null);
            Assert.That(scanner.GetRobotReading(ipc)!.Value.CanRestart, Is.False);
            server.System<MobStateSystem>().ChangeMobState(ipc, MobState.Dead);
            Assert.That(scanner.GetRobotReading(ipc)!.Value.CanRestart, Is.True);
        });
        await pair.CleanReturnAsync();
    }
}
