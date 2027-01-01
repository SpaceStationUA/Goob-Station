// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Text;
using Content.Server._Pirate.Medical;
using Content.Server.GameTicking;
using Content.Server.Medical.Components;
using Content.Shared._Pirate.Medical;
using Content.Shared.ActionBlocker;
using Content.Shared.Atmos;
using Content.Shared.Body.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.IdentityManagement;
using Content.Shared.MedicalScanner;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Paper;
using Content.Shared.Temperature.Components;
using Content.Shared.Traits.Assorted;
using Content.Shared.Verbs;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server.Medical;

public sealed partial class HealthAnalyzerSystem
{
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly GameTicker _ticker = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly PaperSystem _paper = default!;
    [Dependency] private readonly MetaDataSystem _metadata = default!;

    private static readonly TimeSpan PrintInterval = TimeSpan.FromSeconds(10);

    private void InitializeReports()
    {
        Subs.BuiEvents<HealthAnalyzerComponent>(HealthAnalyzerUiKey.Key,
            subs => subs.Event<HealthAnalyzerPrintReportMessage>(OnPrintReport));
        SubscribeLocalEvent<HealthAnalyzerReportComponent, GetVerbsEvent<Verb>>(OnReportVerbs);
    }

    private void CaptureReport(Entity<HealthAnalyzerComponent> scanner, EntityUid user, EntityUid patient)
    {
        // PDAs, implants and the MOD attachment also use the analyzer UI.
        if (!HealthAnalyzerReport.CanPrint(Prototype(scanner.Owner)?.ID) || !scanner.Comp.IsAnalyzerActive ||
            !_uiSystem.IsUiOpen(scanner.Owner, HealthAnalyzerUiKey.Key, user) ||
            !_hands.IsHolding(user, scanner.Owner) ||
            !TryComp<ActorComponent>(user, out var actor) ||
            !TryComp<BodyComponent>(patient, out var body) ||
            !TryComp<MobStateComponent>(patient, out var state) ||
            !TryComp<DamageableComponent>(patient, out var damage))
            return;

        var text = BuildReport(patient, body, state, damage, scanner.Comp.Advanced);
        var report = EnsureComp<HealthAnalyzerReportComponent>(scanner.Owner);
        report.Examiner = user;
        report.User = actor.PlayerSession.UserId;
        report.Text = text;
    }

    private void OnReportVerbs(Entity<HealthAnalyzerReportComponent> scanner, ref GetVerbsEvent<Verb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || !CanReadReport(scanner, user))
            return;

        // The patient may have left and the live scanner window may already be closed.
        args.Verbs.Add(new Verb { Text = HealthAnalyzerReport.PrintLabel, Act = () => PrintReport(scanner, user) });
    }

    private void OnPrintReport(Entity<HealthAnalyzerComponent> scanner, ref HealthAnalyzerPrintReportMessage args)
    {
        if (!HealthAnalyzerReport.CanPrint(Prototype(scanner.Owner)?.ID))
            return;

        if (!TryComp<HealthAnalyzerReportComponent>(scanner.Owner, out var report) ||
            !CanReadReport((scanner.Owner, report), args.Actor))
        {
            var message = Loc.TryGetString("analyzer-report-scan-first", out var text)
                ? text
                : Loc.GetString("health-analyzer-window-no-patient-data-text");
            _popupSystem.PopupEntity(message, scanner.Owner, args.Actor);
            return;
        }

        PrintReport((scanner.Owner, report), args.Actor);
    }

    private bool CanReadReport(Entity<HealthAnalyzerReportComponent> scanner, EntityUid user)
    {
        return scanner.Comp.Examiner == user && TryComp<ActorComponent>(user, out var actor) &&
               scanner.Comp.User == actor.PlayerSession.UserId && _hands.IsHolding(user, scanner.Owner);
    }

    private void PrintReport(Entity<HealthAnalyzerReportComponent> scanner, EntityUid user)
    {
        if (!CanReadReport(scanner, user) || !_blocker.CanInteract(user, scanner.Owner))
            return;

        if (scanner.Comp.NextPrint > _timing.CurTime)
        {
            _popupSystem.PopupEntity(Loc.GetString("forensic-scanner-printer-not-ready"), scanner.Owner, user);
            return;
        }

        if (!_hands.TryGetEmptyHand(user, out _))
        {
            var warning = Loc.TryGetString("analyzer-report-free-hand", out var text)
                ? text
                : Loc.GetString("modsuit-module-hands-full");
            _popupSystem.PopupEntity(warning, scanner.Owner, user);
            return;
        }

        // Never leave a confidential report on the floor if pickup fails.
        var sheet = SpawnAtPosition("Paper", Transform(user).Coordinates);
        if (!_hands.TryPickupAnyHand(user, sheet))
        {
            QueueDel(sheet);
            return;
        }

        scanner.Comp.NextPrint = _timing.CurTime + PrintInterval;
        _metadata.SetEntityName(sheet, Loc.TryGetString("analyzer-report-title", out var title) ? title : Name(scanner.Owner));
        _paper.SetContent(sheet, scanner.Comp.Text);
    }

    private string BuildReport(EntityUid patient, BodyComponent body, MobStateComponent state, DamageableComponent damage, bool advanced)
    {
        var status = state.CurrentState switch
        {
            MobState.Alive => "health-analyzer-window-entity-alive-text",
            MobState.SoftCritical or MobState.Critical => "health-analyzer-window-entity-critical-text",
            MobState.Dead => "health-analyzer-window-entity-dead-text",
            _ => "health-analyzer-window-entity-unknown-text",
        };

        // Use the same displayed identity and filtered solutions as the analyzer tabs.
        var name = Identity.Name(patient, EntityManager);
        var text = new StringBuilder();
        var timeLabel = Loc.TryGetString("analyzer-report-time", out var time) ? time : Loc.GetString("log-probe-label-time");
        text.AppendLine($"[bold]{name}[/bold]");
        text.AppendLine($"{timeLabel}  {_ticker.RoundDuration():hh\\:mm\\:ss}");
        text.AppendLine($"{Loc.GetString("health-analyzer-window-entity-status-text")} {Loc.GetString(status)}");
        if (TryComp<TemperatureComponent>(patient, out var temp) && float.IsFinite(temp.CurrentTemperature))
            text.AppendLine($"{Loc.GetString("health-analyzer-window-entity-temperature-text")} {temp.CurrentTemperature - Atmospherics.T0C:F1} °C");

        if (TryComp<BloodstreamComponent>(patient, out var blood))
        {
            var level = _bloodstreamSystem.GetBloodLevel((patient, blood));
            if (advanced && float.IsFinite(level))
                text.AppendLine($"{Loc.GetString("health-analyzer-window-entity-blood-level-text")} {level * 100:F1} %");
            if (level < blood.BloodlossThreshold)
                text.AppendLine(Loc.GetString("condition-body-low-blood", ("entity", name)));
        }
        if (TryComp<UnrevivableComponent>(patient, out var unrevivable) && unrevivable.Analyzable)
            text.AppendLine(Loc.GetString("condition-body-unrevivable", ("entity", name)));
        foreach (var (part, bleeding) in FetchBleedData(body))
        {
            if (bleeding)
                text.AppendLine(Loc.GetString($"condition-body-bleeding-{part}", ("entity", name)));
        }

        text.AppendLine();
        text.AppendLine($"{Loc.GetString("health-analyzer-window-entity-damage-total-text")} {damage.TotalDamage}");
        foreach (var (group, amount) in damage.DamagePerGroup.OrderByDescending(pair => pair.Value))
        {
            if (amount > 0 && ProtoMan.TryIndex<DamageGroupPrototype>(group, out var prototype))
                text.AppendLine($" • {prototype.LocalizedName}  {amount}");
        }

        if (!advanced)
            return text.ToString();

        foreach (var solution in FetchChemicalData(patient).Values)
        {
            if (solution.Contents.Count == 0)
                continue;

            text.AppendLine();
            text.AppendLine(FormattedMessage.EscapeText(solution.Name ?? Loc.GetString("group-solution-unknown")));
            foreach (var reagent in solution.Contents)
            {
                if (reagent.Quantity > 0 && ProtoMan.TryIndex<ReagentPrototype>(reagent.Reagent.Prototype, out var prototype))
                    text.AppendLine($" • {prototype.LocalizedName}  {reagent.Quantity}");
            }
        }
        return text.ToString();
    }
}
