// SPDX-License-Identifier: AGPL-3.0-or-later
// Independent Pirate scenario based on Starlight's war cards. Never scheduled automatically.

using System.Linq;
using Content.Server.Atmos.EntitySystems;
using Content.Server.GameTicking;
using Content.Server.Nuke;
using Content.Server.RoundEnd;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Systems;
using Content.Server.StationEvents.Events;
using Content.Shared.Atmos;
using Content.Shared.CCVar;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Content.Shared.Mind;
using Content.Shared.Objectives.Components;
using Content.Shared.Station.Components;
using Robust.Shared.Configuration;
using Robust.Shared.Player;
using Robust.Shared.Random;

namespace Content.Server._Pirate.CrewChoice;

[RegisterComponent]
public sealed partial class MobilizationRuleComponent : Component
{
    public EntityUid? Station;
    public bool Confirmed;
    public int Deserters;
}

[RegisterComponent]
public sealed partial class MobilizationConditionComponent : Component
{
    [DataField] public bool Stay;
}

public sealed class MobilizationSystem : StationEventSystem<MobilizationRuleComponent>
{
    [Dependency] private readonly CrewChoiceSystem _choices = default!;
    [Dependency] private readonly CrewTaskSystem _tasks = default!;
    [Dependency] private readonly AtmosphereSystem _atmos = default!;
    [Dependency] private readonly SharedMindSystem _mind = default!;
    [Dependency] private readonly EmergencyShuttleSystem _shuttle = default!;
    [Dependency] private readonly RoundEndSystem _end = default!;
    [Dependency] private readonly IConfigurationManager _config = default!;
    private readonly HashSet<EntityUid> _destroyed = new();
    private readonly HashSet<EntityUid> _mobilized = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MobilizationConditionComponent, ObjectiveGetProgressEvent>(OnProgress);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _destroyed.Clear();
            _mobilized.Clear();
        });
        SubscribeLocalEvent<NukeExplodedEvent>(ev =>
        {
            if (ev.OwningStation is { } station)
                _destroyed.Add(station);
        });
    }

    internal static bool MetQuota(int evacuated, int survivors) =>
        survivors > 0 && evacuated <= survivors && 10L * evacuated > 9L * survivors;

    // Only a minority should stay behind, including on small shifts.
    internal static int DeserterLimit(int eligible, int rolled) =>
        Math.Min((eligible + 1) / 3, rolled);

    internal static bool Habitable(GasMixture? air) =>
        air is { Pressure: >= 80 and <= 140, Temperature: >= 273 and <= 318, TotalMoles: > 0 } &&
        air.GetMoles(Gas.Oxygen) * air.Pressure / air.TotalMoles >= 16 &&
        (air.TotalMoles - air.GetMoles(Gas.Nitrogen) - air.GetMoles(Gas.Oxygen) -
         air.GetMoles(Gas.WaterVapor)) / air.TotalMoles < 0.001f;

    private bool CanStart(EntityUid station)
    {
        return GameTicker.RunLevel == GameRunLevel.InRound && !_destroyed.Contains(station) &&
               !_mobilized.Contains(station) && !_end.IsRoundEndRequested() && !_shuttle.EmergencyShuttleArrived && !_shuttle.ShuttlesLeft &&
               _config.GetCVar(CCVars.EmergencyShuttleEnabled) && HasComp<StationDataComponent>(station) &&
               StationSystem.GetLargestGrid((station, null)) != null &&
               TryComp<StationEmergencyShuttleComponent>(station, out var evac) &&
               HasComp<EmergencyShuttleComponent>(evac.EmergencyShuttle);
    }

    protected override void Started(EntityUid uid, MobilizationRuleComponent component, GameRuleComponent rule,
        GameRuleStartedEvent args)
    {
        base.Started(uid, component, rule, args);
        var active = QueryActiveRules();
        while (active.MoveNext(out var other, out _, out _, out _))
        {
            if (other != uid)
            {
                ForceEndSelf(uid, rule);
                return;
            }
        }

        var query = EntityQueryEnumerator<CrewAssignmentComponent, MindComponent>();
        while (query.MoveNext(out var id, out var crew, out var mind))
        {
            if (crew.Job != "Captain" || mind.OwnedEntity is not { } body || !CanStart(crew.Station) ||
                !_tasks.Eligible(id, body, crew.Station) || Candidates(crew.Station).Count < 2)
                continue;

            var captain = id;
            component.Station = crew.Station;
            if (!_choices.Offer(body, Loc.GetString("mobilization-title"), Loc.GetString("mobilization-invite"),
                    [Loc.GetString("mobilization-confirm")], TimeSpan.FromSeconds(40),
                    _ => Confirm(uid, component, captain, body)))
                continue;

            Robust.Shared.Timing.Timer.Spawn(TimeSpan.FromSeconds(41), () =>
            {
                if (!component.Confirmed && !TerminatingOrDeleted(uid) && GameTicker.IsGameRuleActive(uid))
                    ForceEndSelf(uid);
            });
            return;
        }

        ForceEndSelf(uid, rule);
    }

    private List<Entity<MindComponent>> Candidates(EntityUid station)
    {
        var candidates = new List<Entity<MindComponent>>();
        var query = EntityQueryEnumerator<CrewAssignmentComponent, MindComponent>();
        while (query.MoveNext(out var mindId, out var crew, out var mind))
        {
            if (crew.Job == "Captain" || crew.Station != station || mind.OwnedEntity is not { } body ||
                !HasComp<ActorComponent>(body) || !_tasks.Eligible(mindId, body, station) ||
                !Habitable(_atmos.GetContainingMixture(body)))
                continue;
            candidates.Add((mindId, mind));
        }
        return candidates;
    }

    private void Confirm(EntityUid uid, MobilizationRuleComponent rule, EntityUid captain, EntityUid body)
    {
        if (rule.Confirmed || rule.Station is not { } station || TerminatingOrDeleted(uid) ||
            !GameTicker.IsGameRuleActive(uid) || !CanStart(station) || !_tasks.Eligible(captain, body, station))
            return;

        var team = Candidates(station);
        if (team.Count < 2 || !_mind.TryAddObjective(captain, Comp<MindComponent>(captain), "RRCardWar"))
            return;

        _mobilized.Add(station);
        rule.Confirmed = true;
        RobustRandom.Shuffle(team);
        foreach (var member in team.Take(DeserterLimit(team.Count, RobustRandom.Next(5, 31))))
        {
            if (!_mind.TryAddObjective(member.Owner, member.Comp, "RRCardWarDeserter"))
                continue;

            rule.Deserters++;
            if (TryComp<ActorComponent>(member.Comp.OwnedEntity, out var actor))
                ChatManager.DispatchServerMessage(actor.PlayerSession, Loc.GetString("mobilization-secret"));
        }

        ChatSystem.DispatchStationAnnouncement(station, Loc.GetString("mobilization-announcement"));
    }

    internal (int Escaped, int Alive) CountSurvivors(EntityUid station)
    {
        var escaped = 0;
        var alive = 0;
        var centcomm = _shuttle.GetCentcommMaps();
        var query = EntityQueryEnumerator<CrewAssignmentComponent, MindComponent>();
        while (query.MoveNext(out _, out var crew, out var mind))
        {
            if (crew.Station != station || mind.OwnedEntity is not { } body ||
                TerminatingOrDeleted(body) || _mind.IsCharacterDeadIc(mind))
                continue;

            alive++;
            if (_shuttle.IsTargetEscaping(body) || Transform(body).MapUid is { } map && centcomm.Contains(map))
                escaped++;
        }
        return (escaped, alive);
    }

    internal bool Stayed(EntityUid station, MindComponent mind) =>
        !_destroyed.Contains(station) && mind.OwnedEntity is { } body && !TerminatingOrDeleted(body) &&
        !_mind.IsCharacterDeadIc(mind) && !_shuttle.IsTargetEscaping(body) &&
        StationSystem.GetOwningStation(body) == station;

    private void OnProgress(Entity<MobilizationConditionComponent> ent, ref ObjectiveGetProgressEvent args)
    {
        args.Progress = 0f;
        if (GameTicker.RunLevel != GameRunLevel.PostRound ||
            !TryComp<CrewAssignmentComponent>(args.MindId, out var crew))
            return;

        if (ent.Comp.Stay)
        {
            args.Progress = Stayed(crew.Station, args.Mind) ? 1f : 0f;
            return;
        }

        var (escaped, alive) = CountSurvivors(crew.Station);
        args.Progress = MetQuota(escaped, alive) ? 1f : 0f;
    }

    protected override void AppendRoundEndText(EntityUid uid, MobilizationRuleComponent component,
        GameRuleComponent gameRule, ref RoundEndTextAppendEvent args)
    {
        if (!component.Confirmed || component.Station is not { } station)
            return;

        var (escaped, alive) = CountSurvivors(station);
        args.AddLine(Loc.GetString("mobilization-report", ("escaped", escaped), ("alive", alive),
            ("tasks", component.Deserters),
            ("result", Loc.GetString(MetQuota(escaped, alive) ? "mobilization-success" : "mobilization-failure"))));
    }
}
