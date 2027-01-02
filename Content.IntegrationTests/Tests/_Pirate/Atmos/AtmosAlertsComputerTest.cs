// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Atmos.Monitor.Components;
using Content.Server.Atmos.Monitor.Systems;
using Content.Server.DeviceNetwork.Systems;
using Content.Server.Pinpointer;
using Content.Server.Power.Components;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.Monitor;
using Content.Shared.Pinpointer;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.Atmos;

[TestFixture]
public sealed class AtmosAlertsComputerTest
{
    [Test]
    public async Task ClosedConsolesKeepIndependentLightsAndRefreshMapRegions()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        await server.WaitAssertion(() =>
        {
            var grid = map.Grid;
            var maps = server.System<SharedMapSystem>();
            var devices = server.System<DeviceListSystem>();
            var monitors = server.System<AtmosAlertsComputerSystem>();
            var appearance = server.System<SharedAppearanceSystem>();
            for (var x = 0; x <= 5; x++)
                maps.SetTile(grid.Owner, grid.Comp, new Vector2i(x, 0), map.Tile.Tile);

            EntityUid Spawn(string id, int x) =>
                em.SpawnEntity(id, maps.GridTileToLocal(grid.Owner, grid.Comp, new Vector2i(x, 0)));

            void CheckLight(EntityUid console, AtmosAlarmType expected)
            {
                Assert.That(appearance.TryGetData<int>(console, AtmosAlertsComputerVisuals.ComputerLayerScreen, out var value), Is.True);
                Assert.That(value, Is.EqualTo((int) expected));
            }

            server.System<NavMapSystem>().EnsureNavMap(grid.Owner);
            var nav = em.GetComponent<NavMapComponent>(grid.Owner);
            var first = Spawn("ComputerAlert", 0);
            var second = Spawn("ComputerAlert", 1);
            var air = Spawn("AirAlarm", 2);
            var fire = Spawn("FireAlarm", 3);
            var sensor = Spawn("AirSensor", 4);
            var other = Spawn("AirSensor", 5);
            var airId = em.GetNetEntity(air);
            devices.UpdateDeviceList(air, new[] { sensor });
            em.GetComponent<ApcPowerReceiverComponent>(air).Powered = true;
            em.GetComponent<ApcPowerReceiverComponent>(fire).Powered = true;
            em.GetComponent<AtmosAlarmableComponent>(air).LastAlarmState = AtmosAlarmType.Danger;
            em.GetComponent<AtmosAlarmableComponent>(fire).LastAlarmState = AtmosAlarmType.Warning;
            em.EventBus.RaiseLocalEvent(second, new AtmosAlertsComputerDeviceSilencedMessage(airId));

            monitors.Update(1f);
            CheckLight(first, AtmosAlarmType.Danger);
            CheckLight(second, AtmosAlarmType.Warning);
            var oldSeeds = nav.RegionProperties[airId].Seeds;
            Assert.That(oldSeeds, Is.EquivalentTo(new[] { new Vector2i(4, 0) }));

            devices.UpdateDeviceList(air, new[] { other });
            em.GetComponent<AtmosAlarmableComponent>(air).LastAlarmState = AtmosAlarmType.Emagged;
            em.GetComponent<ApcPowerReceiverComponent>(fire).Powered = false;
            monitors.Update(1f);
            CheckLight(first, AtmosAlarmType.Normal);
            CheckLight(second, AtmosAlarmType.Invalid);
            Assert.That(nav.RegionProperties[airId].Seeds, Is.EquivalentTo(new[] { new Vector2i(5, 0) }));
            Assert.That(oldSeeds, Is.EquivalentTo(new[] { new Vector2i(4, 0) }));

            devices.UpdateDeviceList(air, Array.Empty<EntityUid>());
            monitors.Update(1f);
            Assert.That(nav.RegionProperties.ContainsKey(airId), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
