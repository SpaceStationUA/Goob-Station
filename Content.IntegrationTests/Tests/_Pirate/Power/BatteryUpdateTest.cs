// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Power.Components;
using Content.Shared.Power.EntitySystems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Power;

[TestFixture]
public sealed class BatteryUpdateTest
{
    [Test]
    public async Task RechargeResumesAfterDischargeCapacityChangeAndPause()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var system = server.System<SharedBatterySystem>();
        var metadata = server.System<MetaDataSystem>();
        EntityUid uid = default;
        BatteryComponent battery = default!;
        BatterySelfRechargerComponent recharger = default!;

        await server.WaitAssertion(() =>
        {
            uid = em.SpawnEntity(null, map.GridCoords);
            battery = em.AddComponent<BatteryComponent>(uid);
            system.SetMaxCharge(uid, 100);
            system.SetCharge(uid, 50);
            recharger = em.AddComponent<BatterySelfRechargerComponent>(uid);
            recharger.NextAutoRecharge = null;
            recharger.AutoRechargeRate = 10 * server.Timing.TickRate;
            system.RefreshChargeRate(uid);
        });

        await server.WaitRunTicks(8);
        await server.WaitAssertion(() =>
        {
            Assert.That(battery.State, Is.EqualTo(BatteryState.Full));
            system.UseCharge(uid, 50);
            Assert.That(battery.State, Is.EqualTo(BatteryState.Neither));
            metadata.SetEntityPaused(uid, true);
        });
        await server.WaitRunTicks(10);
        await server.WaitAssertion(() =>
        {
            Assert.That(battery.State, Is.EqualTo(BatteryState.Neither));
            metadata.SetEntityPaused(uid, false);
        });
        await server.WaitRunTicks(8);
        await server.WaitAssertion(() =>
        {
            Assert.That(battery.State, Is.EqualTo(BatteryState.Full));
            system.SetMaxCharge(uid, 150);
            Assert.That(battery.State, Is.EqualTo(BatteryState.Neither));
        });
        await server.WaitRunTicks(8);
        await server.WaitAssertion(() =>
        {
            Assert.That(battery.State, Is.EqualTo(BatteryState.Full));
            recharger.AutoRechargeRate *= -1;
            system.RefreshChargeRate(uid);
        });
        await server.WaitRunTicks(18);
        await server.WaitAssertion(() =>
        {
            Assert.That(battery.State, Is.EqualTo(BatteryState.Empty));
            system.SetCharge(uid, 50);
            system.SetChargeCooldown(uid, TimeSpan.FromSeconds(10d / server.Timing.TickRate));
        });
        await server.WaitRunTicks(7);
        await server.WaitAssertion(() => Assert.That(system.GetCharge(uid), Is.EqualTo(50f)));
        await server.WaitRunTicks(12);
        await server.WaitAssertion(() =>
        {
            Assert.That(battery.State, Is.EqualTo(BatteryState.Empty));
            system.SetCharge(uid, 100);
            em.RemoveComponent<BatteryComponent>(uid);
            battery = em.AddComponent<BatteryComponent>(uid);
            system.SetMaxCharge(uid, 50);
            system.SetCharge(uid, 50);
            system.RefreshChargeRate(uid);
        });
        await server.WaitRunTicks(8);
        await server.WaitAssertion(() => Assert.That(battery.State, Is.EqualTo(BatteryState.Empty)));
        await pair.CleanReturnAsync();
    }
}
