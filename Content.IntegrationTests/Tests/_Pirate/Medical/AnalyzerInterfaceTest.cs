// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client.HealthAnalyzer.UI;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Medical;
using Content.Server.Medical.Components;
using Content.Shared.MedicalScanner;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.IntegrationTests.Tests._Pirate.Medical;

public sealed class AnalyzerInterfaceTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task ScanningABorgShowsBatteryOnClientUntilScanStops()
    {
        var borg = await SpawnTarget("PlayerBorgBattery");
        var scanner = await PlaceInHands("HandheldHealthAnalyzer", enableToggleable: false);
        await Interact();
        await RunSeconds(1.2f);
        await Client.WaitAssertion(() =>
        {
            Assert.That(TryGetBui(HealthAnalyzerUiKey.Key, out _, scanner), Is.True);
            var window = GetWindow<HealthAnalyzerWindow>();
            var charge = window.FindControl<Label>("BatteryReading");
            Assert.That(charge.Visible, Is.True);
            Assert.That(charge.Text, Does.EndWith(" %"));
            Assert.That(window.FindControl<Label>("DecayLabel").Visible, Is.False);
        });

        await Server.WaitPost(() =>
        {
            var uid = ToServer(scanner);
            Server.System<HealthAnalyzerSystem>().StopAnalyzingEntity(
                (uid, SEntMan.GetComponent<HealthAnalyzerComponent>(uid)), ToServer(borg));
        });
        await RunTicks(15);
        await Client.WaitAssertion(() =>
        {
            var window = GetWindow<HealthAnalyzerWindow>();
            Assert.That(window.FindControl<Label>("BatteryReading").Visible, Is.False);
            Assert.That(window.FindControl<Label>("RobotReading").Visible, Is.False);
        });
    }
}
