// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Linq;
using Content.Goobstation.Server.StationEvents.Components;
using Content.Server._Pirate.AntagTricks;
using Content.Server.Administration.Logs;
using Content.Server.GameTicking;
using Content.Server.Popups;
using Content.Server.RoundEnd;
using Content.Server.Shuttles.Systems;
using Content.Server.Station.Components;
using Content.Server.Station.Systems;
using Content.Server.StationEvents;
using Content.Server.StationEvents.Components;
using Content.Shared.ActionBlocker;
using Content.Shared.Charges.Components;
using Content.Shared.Charges.Systems;
using Content.Shared.Database;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.StationRecords;
using Content.Shared.Verbs;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Pirate.Server.AntagTricks;

[RegisterComponent]
public sealed partial class SyndicateDisruptorComponent : Component;

[RegisterComponent]
public sealed partial class DisruptorCooldownComponent : Component
{
    public TimeSpan Until;
}

/// <summary>Starlight's event selector reduced to two administrative incidents and one shared station cooldown.</summary>
public sealed class SyndicateDisruptorSystem : EntitySystem
{
    [Dependency] private readonly GameTicker _ticker = default!;
    [Dependency] private readonly StationSystem _stations = default!;
    [Dependency] private readonly StationJobsSystem _jobs = default!;
    [Dependency] private readonly EventManagerSystem _events = default!;
    [Dependency] private readonly EmergencyShuttleSystem _shuttle = default!;
    [Dependency] private readonly RoundEndSystem _roundEnd = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly SharedChargesSystem _charges = default!;
    [Dependency] private readonly IAdminLogManager _log = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly PopupSystem _popup = default!;

    private static readonly (string Id, string Label, int Minutes)[] Events =
    [
        ("ClericalError", "pirate-disruptor-clerical", 15),
        ("BureaucraticError", "pirate-disruptor-bureaucratic", 25),
    ];

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SyndicateDisruptorComponent, GetVerbsEvent<Verb>>(OnVerbs);
    }

    private void OnVerbs(Entity<SyndicateDisruptorComponent> device, ref GetVerbsEvent<Verb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || !_hands.IsHolding(user, device))
            return;

        foreach (var option in Events)
        {
            args.Verbs.Add(new Verb
            {
                Text = Loc.GetString(option.Label),
                Act = () => Activate(device, user, option.Id, option.Minutes),
            });
        }
    }

    private void Activate(Entity<SyndicateDisruptorComponent> device, EntityUid user, string id, int minutes)
    {
        if (!_hands.IsHolding(user, device) || !_blocker.CanInteract(user, device))
            return;

        if (!_events.EventsEnabled || _ticker.RunLevel != GameRunLevel.InRound ||
            _ticker.RoundDuration() <= TimeSpan.Zero || _roundEnd.IsRoundEndRequested() ||
            _roundEnd.ExpectedCountdownEnd != null || _shuttle.EmergencyShuttleArrived || _shuttle.ShuttlesLeft ||
            _stations.GetOwningStation(user) is not { } station ||
            TryComp<DisruptorCooldownComponent>(station, out var cooldown) && cooldown.Until > _timing.CurTime ||
            _ticker.IsGameRuleAdded(id) || !HasTarget(station, id) || !AllowedByScheduler(id) ||
            !TryComp<LimitedChargesComponent>(device, out var charges) || !_charges.TryUseCharge((device, charges)))
        {
            _popup.PopupEntity(Loc.GetString("pirate-disruptor-unavailable"), device, user);
            return;
        }

        EnsureComp<DisruptorCooldownComponent>(station).Until = _timing.CurTime + TimeSpan.FromMinutes(minutes);
        var rule = _ticker.AddGameRule(id);
        AddComp<DisruptorTargetComponent>(rule).Station = station;
        _log.Add(LogType.Action, LogImpact.High,
            $"{ToPrettyString(user):user} used {ToPrettyString(device):device} on {ToPrettyString(station):station} to trigger {id}.");
    }

    private bool HasTarget(EntityUid station, string id)
    {
        if (!HasComp<StationEventEligibleComponent>(station))
            return false;

        if (id == "ClericalError")
            return TryComp<StationRecordsComponent>(station, out var records) && records.Records.Keys.Count > 0;

        return id == "BureaucraticError" && HasComp<StationJobsComponent>(station) &&
               _prototypes.Index<EntityPrototype>(id).TryGetComponent<BureaucraticErrorRuleComponent>(
                   out var rule, EntityManager.ComponentFactory) &&
               _jobs.GetJobs(station).Keys.Any(job => !rule.IgnoredJobs.Contains(job));
    }

    private bool AllowedByScheduler(string id)
    {
        var available = _events.AvailableEvents();
        var proto = _prototypes.Index<EntityPrototype>(id);
        if (!available.ContainsKey(proto))
            return false;

        var rules = EntityQueryEnumerator<GameRuleComponent>();
        while (rules.MoveNext(out var rule, out var data))
        {
            if (!_ticker.IsGameRuleActive(rule, data))
                continue;

            // The director can override its default table for the current story.
            if (TryComp<GameDirectorComponent>(rule, out var director))
            {
                if (director.PossibleEvents.Any(e => e.StationEvent.Id == id && e.Weight > 0))
                    return true;
                continue;
            }

            var table = CompOrNull<SelectedGameRulesComponent>(rule)?.ScheduledGameRules
                        ?? CompOrNull<BasicStationEventSchedulerComponent>(rule)?.ScheduledGameRules
                        ?? CompOrNull<RampingStationEventSchedulerComponent>(rule)?.ScheduledGameRules;
            if (table != null && _events.TryBuildLimitedEvents(table, available, out var permitted) &&
                permitted.ContainsKey(proto))
                return true;
        }

        return false;
    }
}
