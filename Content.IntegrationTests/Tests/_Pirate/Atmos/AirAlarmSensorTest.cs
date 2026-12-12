// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using Content.Client.Atmos.Monitor.UI;
using Content.Server.Atmos.Monitor.Components;
using Content.Server.Atmos.Monitor.Systems;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Monitor;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._Pirate.Atmos;

[TestFixture]
public sealed class AirAlarmSensorTest
{
    [Test]
    public async Task MissingGasThresholdDoesNotBreakSensorUpdatesOrCopying()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var data = new AtmosSensorData(100, 293, 1, AtmosAlarmType.Normal,
            new() { [Gas.Oxygen] = 1, [Gas.Fungalin] = 0 },
            new(), new(), new() { [Gas.Oxygen] = new() { Ignore = true } });

        await pair.Client.WaitAssertion(() =>
        {
            var localization = pair.Client.ResolveDependency<ILocalizationManager>();
            var culture = localization.DefaultCulture;
            try
            {
                localization.SetCulture(CultureInfo.GetCultureInfo("uk-UA"));
                using var window = new AirAlarmWindow();
                window.UpdateDeviceData("sensor", data);
                window.UpdateDeviceData("sensor", data);
                Assert.That(window.FindControl<BoxContainer>("CSensorContainer").ChildCount, Is.EqualTo(1));
            }
            finally
            {
                localization.SetCulture(culture!);
            }
        });

        await server.WaitAssertion(() =>
        {
            foreach (var prototype in new[] { "AirSensor", "AirSensorVox" })
            {
                var sensor = server.EntMan.SpawnAttachedTo(prototype, map.GridCoords);
                var thresholds = server.EntMan.GetComponent<AtmosMonitorComponent>(sensor).GasThresholds!;
                Assert.That(thresholds.Keys, Is.EquivalentTo(Enum.GetValues<Gas>()), prototype);
                var fungalin = thresholds[Gas.Fungalin];
                server.System<AtmosMonitorSystem>().SetAllThresholds(sensor, data);
                Assert.That(thresholds[Gas.Oxygen].Ignore, Is.True);
                Assert.That(thresholds[Gas.Fungalin], Is.SameAs(fungalin));
            }
        });
        await pair.CleanReturnAsync();
    }
}
