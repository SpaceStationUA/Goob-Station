// SPDX-License-Identifier: MIT
// Ported from ss14Starlight/space-station-14#7400.

using System.Linq;
using System.Text;
using Content.Shared.Verbs;
using Content.Server.Popups;
using Content.Server.Power.EntitySystems;
using Content.Shared._Pirate.StationGoals;
using Content.Shared.Access.Systems;
using Content.Shared.Paper;
using Content.Shared.Popups;
using Content.Shared.Power;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server._Pirate.StationGoals;

public sealed partial class StationGoalSystem
{
    [Dependency] private UserInterfaceSystem _ui = default!;
    [Dependency] private AccessReaderSystem _access = default!;
    [Dependency] private PopupSystem _popup = default!;
    [Dependency] private PaperSystem _paper = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private MetaDataSystem _metaData = default!;

    private void InitializeConsole()
    {
        SubscribeLocalEvent<StationGoalConsoleComponent, GetVerbsEvent<ActivationVerb>>(OnGetVerbs);
        SubscribeLocalEvent<StationGoalConsoleComponent, PowerChangedEvent>(OnPowerChanged);
        Subs.BuiEvents<StationGoalConsoleComponent>(StationGoalConsoleUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnConsoleOpened);
            subs.Event<StationGoalStartVoteMessage>(OnStartVote);
            subs.Event<StationGoalVoteMessage>(OnVote);
            subs.Event<StationGoalPrintMessage>(OnPrint);
        });
    }

    // Pirate uses the existing command computers so mapped stations have access at round start.
    private void OnGetVerbs(Entity<StationGoalConsoleComponent> ent, ref GetVerbsEvent<ActivationVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !this.IsPowered(ent.Owner, EntityManager) || !TryGetStation(ent, out _))
            return;

        var user = args.User;
        args.Verbs.Add(new ActivationVerb
        {
            Text = Loc.GetString("station-goal-console-title"),
            Act = () =>
            {
                if (CheckAccess(ent, user))
                    _ui.TryOpenUi(ent.Owner, StationGoalConsoleUiKey.Key, user);
            },
        });
    }

    private void OnPowerChanged(Entity<StationGoalConsoleComponent> ent, ref PowerChangedEvent args)
    {
        if (!args.Powered)
            _ui.CloseUi(ent.Owner, StationGoalConsoleUiKey.Key);
    }

    private void OnConsoleOpened(Entity<StationGoalConsoleComponent> ent, ref BoundUIOpenedEvent args)
        => UpdateConsole(ent);

    private void OnStartVote(Entity<StationGoalConsoleComponent> ent, ref StationGoalStartVoteMessage args)
    {
        if (!CheckAccess(ent, args.Actor) || !TryGetStation(ent, out var station))
            return;

        if (!TryComp<ActorComponent>(args.Actor, out var actor) || !IsEligibleVoter(station, actor.PlayerSession))
        {
            _popup.PopupEntity(Loc.GetString("station-goal-console-not-eligible"), ent, args.Actor, PopupType.SmallCaution);
            return;
        }

        if (!TryStartVote(station))
        {
            _popup.PopupEntity(Loc.GetString("station-goal-console-vote-unavailable"), ent, args.Actor);
            return;
        }

        _adminLog.Add(Shared.Database.LogType.Action, Shared.Database.LogImpact.Low,
            $"{ToPrettyString(args.Actor):player} started a station goal vote on {ToPrettyString(station):station}");
    }

    private void OnVote(Entity<StationGoalConsoleComponent> ent, ref StationGoalVoteMessage args)
    {
        if (!CheckAccess(ent, args.Actor)
            || !TryGetStation(ent, out var station)
            || !TryComp<ActorComponent>(args.Actor, out var actor))
            return;

        if (!IsEligibleVoter(station, actor.PlayerSession))
        {
            _popup.PopupEntity(Loc.GetString("station-goal-console-not-eligible"), ent, args.Actor, PopupType.SmallCaution);
            return;
        }

        TryVote(station, actor.PlayerSession, Name(args.Actor), args.Goal);
    }

    private void OnPrint(Entity<StationGoalConsoleComponent> ent, ref StationGoalPrintMessage args)
    {
        if (!CheckAccess(ent, args.Actor) || !TryGetStation(ent, out var station))
            return;

        var now = _timing.CurTime;
        if (now < ent.Comp.NextPrint)
            return;

        ent.Comp.NextPrint = now + ent.Comp.PrintCooldown;

        var paper = SpawnAtPosition(ent.Comp.PaperPrototype, Transform(ent).Coordinates);
        _metaData.SetEntityName(paper, Loc.GetString("station-goal-paper-name"));
        _paper.SetContent(paper, BuildSheet(station));
        _audio.PlayPvs(ent.Comp.PrintSound, ent);
    }

    private bool CheckAccess(EntityUid console, EntityUid user)
    {
        if (!this.IsPowered(console, EntityManager))
            return false;

        if (_access.IsAllowed(user, console))
            return true;

        _popup.PopupEntity(Loc.GetString("station-goal-console-access-denied"), console, user, PopupType.SmallCaution);
        return false;
    }

    private bool TryGetStation(EntityUid console, out Entity<StationGoalsComponent> station)
    {
        station = default;
        if (_station.GetOwningStation(console) is not { } uid || !TryComp<StationGoalsComponent>(uid, out var comp))
            return false;

        station = (uid, comp);
        return true;
    }

    /// <summary>
    /// Pushes the current state to every open goal console on the station.
    /// </summary>
    public void UpdateConsoles(EntityUid station)
    {
        var query = EntityQueryEnumerator<StationGoalConsoleComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (_station.GetOwningStation(uid) == station)
                UpdateConsole((uid, comp));
        }
    }

    private void UpdateConsole(Entity<StationGoalConsoleComponent> ent)
    {
        if (!_ui.IsUiOpen(ent.Owner, StationGoalConsoleUiKey.Key))
            return;

        var state = new StationGoalConsoleState();
        if (TryGetStation(ent, out var station))
            FillState(station, state);

        _ui.SetUiState(ent.Owner, StationGoalConsoleUiKey.Key, state);
    }

    private void FillState(Entity<StationGoalsComponent> station, StationGoalConsoleState state)
    {
        var comp = station.Comp;
        state.HasStation = true;
        state.NextRefresh = comp.NextRefresh;
        state.MaxActive = comp.MaxActive;

        var votes = comp.Vote != null ? CurrentVotes(station, comp.Vote).ToList() : [];
        foreach (var goal in comp.Offers)
        {
            var offer = new StationGoalOfferState
            {
                Goal = goal,
                Request = goal == CommandGoal ? comp.CommandRequest : null,
                Available = comp.Vote?.Candidates.Contains(goal) ?? CanPick(comp, goal),
            };

            foreach (var vote in votes)
            {
                if (vote.Goal == goal)
                    offer.Voters.Add(vote.Name);
            }

            state.Offers.Add(offer);
        }

        foreach (var active in comp.Active)
        {
            if (!_proto.Resolve(active.Goal, out var goal))
                continue;

            var activeState = new StationGoalActiveState { Goal = active.Goal, Deadline = active.Deadline };
            for (var i = 0; i < goal.Objectives.Count; i++)
            {
                activeState.Objectives.Add(new StationGoalObjectiveState
                {
                    Text = active.Goal == CommandGoal ? GoalDescription(comp, goal) : goal.Objectives[i].GetText(),
                    Current = active.Progress[i].Value,
                    Target = goal.Objectives[i].GetTarget(),
                    SalesByKind = GetSalesByKind(goal.Objectives[i], active.Progress[i]),
                });
            }

            state.Active.Add(activeState);
        }

        if (comp.Vote != null)
        {
            state.VoteEnd = comp.Vote.End;
            state.VotesCast = votes.Count;
            state.Voters = CountVoters(station);
        }
    }

    private List<(string Name, int Current, int Target)>? GetSalesByKind(
        StationGoalObjective objective, StationGoalObjectiveProgress progress)
    {
        if (objective is not SellGoalObjective { Kinds: > 1 } sale)
            return null;

        return progress.Kinds
            .Select(entry => (
                Name: _proto.TryIndex<EntityPrototype>(entry.Key, out var proto) ? proto.Name : entry.Key,
                Current: Math.Min(entry.Value, sale.Amount),
                Target: sale.Amount))
            .OrderByDescending(item => item.Current)
            .ThenBy(item => item.Name)
            .ToList();
    }

    private string BuildSheet(Entity<StationGoalsComponent> station)
    {
        var sb = new StringBuilder();
        sb.AppendLine(Loc.GetString("station-goal-paper-header", ("station", Name(station))));
        sb.AppendLine();

        if (station.Comp.Active.Count == 0)
        {
            sb.AppendLine(Loc.GetString("station-goal-paper-none"));
            return sb.ToString();
        }

        foreach (var active in station.Comp.Active)
        {
            if (!_proto.Resolve(active.Goal, out var goal))
                continue;

            sb.AppendLine(Loc.GetString("station-goal-paper-goal", ("name", Loc.GetString(goal.Name))));
            sb.AppendLine(Loc.GetString("station-goal-paper-departments", ("departments", DepartmentList(goal))));
            sb.AppendLine(GoalDescription(station.Comp, goal));

            if (goal.Instructions is { } instructions)
            {
                sb.AppendLine();
                sb.AppendLine(Loc.GetString(instructions));
            }

            sb.AppendLine();
            sb.AppendLine(Loc.GetString("station-goal-paper-objectives"));
            for (var i = 0; i < goal.Objectives.Count; i++)
            {
                var objective = goal.Objectives[i];
                var sales = GetSalesByKind(objective, active.Progress[i]);
                sb.AppendLine(Loc.GetString(sales == null ? "station-goal-paper-objective" : "station-goal-paper-sales",
                    ("text", objective.GetText()),
                    ("current", MathF.Floor(active.Progress[i].Value)),
                    ("target", objective.GetTarget())));

                if (sales == null)
                    continue;

                foreach (var (name, current, target) in sales)
                    sb.AppendLine($"    {FormattedMessage.EscapeText(name)} — {current}/{target}");
            }

            if (active.Deadline is { } deadline)
            {
                var left = deadline - _timing.CurTime;
                sb.AppendLine(Loc.GetString("station-goal-paper-deadline", ("minutes", Math.Max(0, (int) left.TotalMinutes))));
            }

            sb.AppendLine(Loc.GetString("station-goal-paper-rewards",
                ("departmentReward", goal.DepartmentReward),
                ("personalReward", goal.PersonalReward)));
            sb.AppendLine();
        }

        return sb.ToString();
    }
}
