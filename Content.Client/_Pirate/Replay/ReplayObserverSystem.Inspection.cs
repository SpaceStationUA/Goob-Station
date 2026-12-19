// SPDX-FileCopyrightText: 2026 Starlight contributors
// SPDX-License-Identifier: MIT

using System.Linq;
using Content.Client._Pirate.Replay.UI;
using Content.Client.Paper.UI;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Paper;
using Content.Shared.Verbs;
using Robust.Shared.Utility;

namespace Content.Client._Pirate.Replay;

// Pirate: allow a read-only health report from recorded damage, even without an analyzer scan.
public sealed partial class ReplayObserverSystem
{
    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;

    private enum Report { Solutions, Health }

    private readonly Dictionary<(EntityUid Target, Report Kind), ReplayInspectionWindow> _reports = new();
    private readonly List<(EntityUid Target, Report Kind)> _reportScratch = new();
    private readonly Dictionary<EntityUid, PaperWindow> _papers = new();
    private float _reportRefresh;
    private int _lastReportIndex = -1;

    private void AddInspectionVerbs(GetVerbsEvent<Verb> ev)
    {
        var target = ev.Target;
        if (HasComp<SolutionContainerManagerComponent>(target) || HasComp<SolutionComponent>(target))
            Add(Report.Solutions, "replay-observer-verb-view-solutions", "drink");
        if (HasComp<MobStateComponent>(target) && HasComp<DamageableComponent>(target))
            Add(Report.Health, "replay-observer-verb-view-health", "information");

        void Add(Report kind, string name, string icon)
        {
            ev.Verbs.Add(new Verb
            {
                Text = Loc.GetString(name),
                Icon = new SpriteSpecifier.Texture(new ResPath($"/Textures/Interface/VerbIcons/{icon}.svg.192dpi.png")),
                Act = () => ShowReport(target, kind),
                ClientExclusive = true,
                Priority = 9,
            });
        }
    }

    private void ShowReport(EntityUid target, Report kind)
    {
        if (!IsViewing() || !Exists(target))
            return;

        var key = (target, kind);
        if (_reports.TryGetValue(key, out var existing))
        {
            existing.MoveToFront();
            return;
        }

        var window = new ReplayInspectionWindow { Title = Name(target) };
        window.OnClose += () => _reports.Remove(key);
        _reports.Add(key, window);
        window.SetContents(BuildReport(target, kind));
        window.OpenCenteredLeft();
    }

    private void ShowPaper(EntityUid target, PaperComponent paper)
    {
        if (_papers.TryGetValue(target, out var existing))
        {
            existing.MoveToFront();
            return;
        }

        var window = new PaperWindow();
        window.OnClose += () => _papers.Remove(target);
        _papers.Add(target, window);
        window.OpenReplayPaper(target, paper);
    }

    private void UpdateReports(float frameTime)
    {
        if (_reports.Count == 0 && _papers.Count == 0)
            return;

        if (!IsViewing())
        {
            CloseReports();
            return;
        }

        if (_replayPlayback.Replay is not { } replay || _lastReportIndex == replay.CurrentIndex)
            return;

        _reportRefresh += frameTime;
        if (_reportRefresh < 0.2f)
            return;

        _lastReportIndex = replay.CurrentIndex;
        _reportRefresh = 0f;
        foreach (var (target, paper) in _papers)
        {
            if (TryComp<PaperComponent>(target, out var component))
                paper.RefreshReplayPaper(component);
            else
                paper.Close();
        }

        _reportScratch.Clear();
        _reportScratch.AddRange(_reports.Keys);
        foreach (var key in _reportScratch)
        {
            var window = _reports[key];
            if (!Exists(key.Target))
            {
                window.Close();
                continue;
            }

            window.SetContents(BuildReport(key.Target, key.Kind));
        }
    }

    private void CloseReports()
    {
        foreach (var window in _reports.Values.ToArray())
            window.Close();

        _reports.Clear();
        foreach (var paper in _papers.Values.ToArray())
            paper.Close();

        _papers.Clear();
        _lastReportIndex = -1;
        _reportRefresh = 0f;
    }

    private FormattedMessage BuildReport(EntityUid target, Report kind) =>
        kind == Report.Health ? BuildHealth(target) : BuildSolutions(target);

    private FormattedMessage BuildHealth(EntityUid target)
    {
        if (!TryComp<MobStateComponent>(target, out var mob) || !TryComp<DamageableComponent>(target, out var damage))
            return FormattedMessage.FromUnformatted(Loc.GetString("health-analyzer-window-entity-unknown-text"));

        var state = mob.CurrentState switch
        {
            MobState.Alive => "health-analyzer-window-entity-alive-text",
            MobState.SoftCritical or MobState.Critical => "health-analyzer-window-entity-critical-text",
            MobState.Dead => "health-analyzer-window-entity-dead-text",
            _ => "health-analyzer-window-entity-unknown-text",
        };
        var msg = FormattedMessage.FromUnformatted(Loc.GetString(state));
        msg.PushNewline();
        msg.AddText(Loc.GetString("replay-observer-health-damage", ("amount", damage.TotalDamage)));
        foreach (var (id, amount) in damage.Damage.DamageDict.OrderByDescending(pair => pair.Value))
        {
            if (amount <= 0 || !_proto.TryIndex<DamageTypePrototype>(id, out var type))
                continue;

            msg.PushNewline();
            msg.AddText(Loc.GetString("health-analyzer-window-damage-type-text",
                ("damageType", type.LocalizedName),
                ("amount", amount)));
        }

        return msg;
    }

    private FormattedMessage BuildSolutions(EntityUid target)
    {
        var msg = new FormattedMessage();
        foreach (var (name, solution) in _solutions.EnumerateSolutions(new Entity<SolutionContainerManagerComponent?>(target, null)))
        {
            if (!msg.IsEmpty)
                msg.PushNewline();

            AppendSolution(msg, name ?? Loc.GetString("replay-observer-default-solution"), solution.Comp.Solution);
        }

        if (msg.IsEmpty)
            msg.AddMarkupOrThrow(Loc.GetString("replay-observer-solutions-none"));

        return msg;
    }

    private void AppendSolution(FormattedMessage msg, string name, Solution solution)
    {
        msg.AddMarkupOrThrow(Loc.GetString("replay-observer-solution-header",
            ("name", name),
            ("volume", solution.Volume),
            ("max", solution.MaxVolume)));

        var reagents = solution.GetReagentPrototypes(_proto)
            .OrderByDescending(pair => pair.Value.Value)
            .ThenBy(pair => pair.Key.LocalizedName);

        foreach (var (proto, quantity) in reagents)
        {
            msg.PushNewline();
            msg.AddMarkupOrThrow(Loc.GetString("scannable-solution-chemical",
                ("type", proto.LocalizedName),
                ("color", proto.SubstanceColor.ToHexNoAlpha()),
                ("amount", quantity)));
        }

        if (solution.Volume > 0)
        {
            msg.PushNewline();
            msg.AddMarkupOrThrow(Loc.GetString("scannable-solution-temperature",
                ("temperature", Math.Round(solution.Temperature))));
        }
    }
}
