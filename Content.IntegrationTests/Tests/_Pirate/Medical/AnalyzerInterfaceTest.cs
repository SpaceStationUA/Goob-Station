// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Client.HealthAnalyzer.UI;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._Pirate.Medical;
using Content.Server.Medical;
using Content.Server.Medical.Components;
using Content.Shared._Pirate.Medical;
using Content.Shared.IdentityManagement;
using Content.Shared.MedicalScanner;
using Content.Shared.Paper;
using Content.Shared.Verbs;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._Pirate.Medical;

public sealed class AnalyzerInterfaceTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [TestCase("HandheldHealthAnalyzer", false)]
    [TestCase("AdvancedHealthAnalyzer", true)]
    public async Task HandheldReportSurvivesPatientLeavingAndLimitsCopies(string prototype, bool advanced)
    {
        var target = await SpawnTarget("MobHuman");
        var scanner = await PlaceInHands(prototype, enableToggleable: false);
        await Interact();
        await RunSeconds(1.2f);
        await Client.WaitAssertion(() =>
            Assert.That(GetWindow<HealthAnalyzerWindow>().FindControl<Button>("PrintReport").Visible, Is.True));
        await CloseBui(HealthAnalyzerUiKey.Key, scanner);

        var snapshot = string.Empty;
        await Server.WaitAssertion(() =>
        {
            var patient = ToServer(target);
            snapshot = SEntMan.GetComponent<HealthAnalyzerReportComponent>(ToServer(scanner)).Text;
            Assert.That(snapshot, Does.Contain(Identity.Name(patient, SEntMan)));
            Assert.That(snapshot.Contains(Loc.GetString("health-analyzer-window-entity-blood-level-text")), Is.EqualTo(advanced));
            Transform.SetCoordinates(patient, SEntMan.GetCoordinates(TargetCoords).Offset(new Vector2(5, 0)));
        });
        await RunSeconds(1.2f);
        await Server.WaitAssertion(() =>
        {
            var device = ToServer(scanner);
            var print = Server.System<SharedVerbSystem>().GetLocalVerbs(device, SPlayer, typeof(Verb))
                .Single(verb => verb.Text == HealthAnalyzerReport.PrintLabel);
            print.Act!();
            var paper = SEntMan.EntityQuery<PaperComponent>().Single(sheet => HandSys.IsHolding(SPlayer, sheet.Owner));
            Assert.That(paper.Content, Is.EqualTo(snapshot));
            SEntMan.DeleteEntity(paper.Owner);

            print.Act!();
            Assert.That(SEntMan.EntityQuery<PaperComponent>().Any(sheet => HandSys.IsHolding(SPlayer, sheet.Owner)), Is.False);
        });
    }

    [Test]
    public async Task PrintButtonRequiresTheOriginalExaminer()
    {
        await SpawnTarget("MobHuman");
        var scanner = await PlaceInHands("HandheldHealthAnalyzer", enableToggleable: false);
        await Interact();
        await RunSeconds(1.2f);
        await Server.WaitPost(() => SEntMan.GetComponent<HealthAnalyzerReportComponent>(ToServer(scanner)).Examiner = default);
        await SendBui(HealthAnalyzerUiKey.Key, new HealthAnalyzerPrintReportMessage(), scanner);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityQuery<PaperComponent>().Any(sheet => HandSys.IsHolding(SPlayer, sheet.Owner)), Is.False);
            SEntMan.GetComponent<HealthAnalyzerReportComponent>(ToServer(scanner)).Examiner = SPlayer;
        });
        await ClickControl<HealthAnalyzerWindow>("PrintReport");
        await RunTicks(15);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.EntityQuery<PaperComponent>().Count(sheet => HandSys.IsHolding(SPlayer, sheet.Owner)), Is.EqualTo(1)));
    }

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
