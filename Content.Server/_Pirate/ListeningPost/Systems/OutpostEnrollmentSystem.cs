// SPDX-License-Identifier: AGPL-3.0-or-later
// Group recruitment and listening post based on Moffstation (c76ab7b2f2f4e2e4305f748e169e2c879fb54fcc).

using System.Linq;
using System.Numerics;
using Content.Server._Pirate.Antag;
using Content.Server._Pirate.CrewChoice;
using Content.Server.Administration.Managers;
using Content.Server.Antag;
using Content.Server.Antag.Components;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Events;
using Content.Server.Ghost;
using Content.Server.Radio;
using Content.Server.StationEvents.Events;
using Content.Shared.GameTicking.Components;
using Content.Shared.Ghost;
using Content.Shared.Mind;
using Content.Shared.Objectives.Components;
using Content.Shared.Players;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.Server._Pirate.ListeningPost.Systems;

[RegisterComponent]
public sealed partial class OutpostEnrollmentComponent : Component
{
    public TimeSpan? Deadline;
    public readonly Dictionary<ICommonSession, EntityUid> Enrolled = new();
    public EntityUid? Grid;
    public EntityUid? Station;
    public readonly List<EntityUid> Seats = new();
}

[RegisterComponent]
public sealed partial class OutpostSeatComponent : Component;

[RegisterComponent]
public sealed partial class OutpostAgentComponent : Component
{
    public EntityUid Home;
    public EntityUid Station;
    public bool Intercepted;
}

[RegisterComponent]
public sealed partial class OutpostConditionComponent : Component;

public sealed class OutpostEnrollmentSystem : StationEventSystem<OutpostEnrollmentComponent>
{
    [Dependency] private readonly CrewChoiceSystem _choices = default!;
    [Dependency] private readonly AntagSelectionSystem _antags = default!;
    [Dependency] private readonly GhostSystem _ghosts = default!;
    [Dependency] private readonly IBanManager _bans = default!;
    [Dependency] private readonly MapLoaderSystem _loader = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedMindSystem _mind = default!;
    private static readonly ResPath MapPath = new("/Maps/_Pirate/Nonstations/LPO.yml");
    internal static readonly TimeSpan Enrollment = TimeSpan.FromMinutes(1);
    internal const int TeamSize = 2;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<OutpostEnrollmentComponent, AntagSelectLocationEvent>(OnLocation);
        SubscribeLocalEvent<OutpostAgentComponent, HeadsetRadioReceiveRelayEvent>(OnHeard);
        SubscribeLocalEvent<OutpostConditionComponent, ObjectiveGetProgressEvent>(OnProgress);
    }

    protected override void Started(EntityUid uid, OutpostEnrollmentComponent component,
        GameRuleComponent rule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, rule, args);
        component.Deadline = Timing.CurTime + Enrollment;
        var query = EntityQueryEnumerator<GhostComponent, ActorComponent>();
        while (query.MoveNext(out var ghost, out _, out var actor))
        {
            var session = actor.PlayerSession;
            var original = ghost;
            if (!Eligible(uid, session, original))
                continue;

            _choices.Offer(ghost, Loc.GetString("roles-antag-syndicate-spy"), Loc.GetString("outpost-invite"),
                [Loc.GetString("outpost-enroll")], Enrollment, _ =>
                {
                    if (component.Deadline is not { } until || Timing.CurTime >= until ||
                        !GameTicker.IsGameRuleActive(uid) || !Eligible(uid, session, original))
                        return;

                    component.Enrolled[session] = original;
                    ChatManager.DispatchServerMessage(session, Loc.GetString("outpost-enrolled"));
                });
        }
    }

    private bool Eligible(EntityUid rule, ICommonSession player, EntityUid ghost)
    {
        if (GameTicker.RunLevel != GameRunLevel.InRound || player.Status != SessionStatus.InGame ||
            player.AttachedEntity != ghost || TerminatingOrDeleted(ghost) ||
            player.GetMind() == null || !TryComp<GhostComponent>(ghost, out var observer) || !observer.CanTakeGhostRoles)
            return false;

        var selection = Comp<AntagSelectionComponent>(rule);
        var def = selection.Definitions.Single();
        if (_bans.IsRoleBanned(player, def.PrefRoles) ||
            !_antags.IsSessionValid((rule, selection), player, def) || !_antags.IsEntityValid(ghost, def))
            return false;

        var permission = new IsRoleAllowedEvent(player, null, def.PrefRoles);
        RaiseLocalEvent(ref permission);
        if (permission.Cancelled)
            return false;

        // Check the current SecretTP budget before committing the post or either player.
        var assignment = new PirateAntagAssignmentAttemptEvent(rule, player, def, RequiredSlots: TeamSize);
        RaiseLocalEvent(rule, ref assignment, true);
        return !assignment.Cancelled;
    }

    private List<ICommonSession> Draw(EntityUid uid, OutpostEnrollmentComponent component)
    {
        // Joining a different ghost role, reconnecting or being revived invalidates that entry.
        var pool = component.Enrolled.Where(entry => Eligible(uid, entry.Key, entry.Value))
            .Select(entry => entry.Key).ToList();
        RobustRandom.Shuffle(pool);
        return pool;
    }

    internal static List<T> FillTeam<T>(IEnumerable<T> volunteers, Func<T, bool> assign)
    {
        var pool = volunteers.Distinct().ToList();
        if (pool.Count < TeamSize)
            return [];

        var team = new List<T>(TeamSize);
        foreach (var candidate in pool)
        {
            if (!assign(candidate))
                continue;

            team.Add(candidate);
            if (team.Count == TeamSize)
                break;
        }
        return team;
    }

    protected override void ActiveTick(EntityUid uid, OutpostEnrollmentComponent component,
        GameRuleComponent gameRule, float frameTime)
    {
        if (component.Deadline is not { } until || Timing.CurTime < until)
            return;

        component.Deadline = null;
        var pool = Draw(uid, component);
        var team = new List<ICommonSession>();
        if (pool.Count >= TeamSize && TryGetRandomStation(out var station) &&
            StationSystem.GetLargestGrid((station.Value, null)) is { } main &&
            LoadOutpost(component, _transform.GetMapCoordinates(main)))
        {
            component.Station = station;
            team = AssignTeam(uid, component, pool);
        }

        foreach (var (volunteer, ghost) in component.Enrolled)
        {
            if (!team.Contains(volunteer) && volunteer.Status == SessionStatus.InGame &&
                volunteer.AttachedEntity == ghost)
                ChatManager.DispatchServerMessage(volunteer,
                    Loc.GetString(team.Count == 0 ? "outpost-not-enough" : "outpost-not-chosen"));
        }
        component.Enrolled.Clear();
        if (team.Count == 0)
        {
            QueueDel(component.Grid);
            Fallback(uid);
        }
    }

    internal List<ICommonSession> AssignTeam(EntityUid uid, OutpostEnrollmentComponent component,
        List<ICommonSession> pool)
    {
        var selection = Comp<AntagSelectionComponent>(uid);
        var def = selection.Definitions.Single();
        var original = new Dictionary<ICommonSession, (EntityUid Mind, EntityCoordinates Position, bool CanReturn)>();

        // Keep the rest of the shuffled pool as replacements. AssignedSessions is modified
        // before the character has spawned, so only a successful MakeAntag counts.
        var team = FillTeam(pool, member =>
        {
            var ghost = component.Enrolled[member];
            if (member.AttachedEntity != ghost || member.GetMind() is not { } mind ||
                !TryComp<GhostComponent>(ghost, out var observer) || !observer.CanTakeGhostRoles)
                return false;

            original[member] = (mind, Transform(ghost).Coordinates, observer.CanReturnToBody);
            if (_antags.MakeAntag((uid, selection), member, def, ignoreSpawner: true))
                return true;

            selection.AssignedSessions.Remove(member);
            selection.PreSelectedSessions.GetValueOrDefault(def)?.Remove(member);
            return false;
        });
        if (team.Count == TeamSize)
            return team;

        // No replacements left. Detaching an observer queued its ghost for deletion.
        // Restore the original mind on a fresh observer before discarding the failed post.
        foreach (var member in team)
        {
            var (mind, position, canReturn) = original[member];
            var body = member.AttachedEntity;
            var spyMind = member.GetMind();
            _mind.WipeMind(spyMind);
            _mind.UnVisit(mind);
            _ghosts.SpawnGhost((mind, null), position, canReturn);
            _mind.SetUserId(mind, member.UserId);
            QueueDel(body);
            QueueDel(spyMind);
            ChatManager.DispatchServerMessage(member, Loc.GetString("outpost-not-enough"));
        }
        selection.AssignedMinds.Clear();
        selection.AssignedSessions.Clear();
        selection.PreSelectedSessions.Clear();
        return [];
    }

    private void Fallback(EntityUid uid)
    {
        ForceEndSelf(uid);
        if (GameTicker.RunLevel == GameRunLevel.InRound)
            GameTicker.StartGameRule(RobustRandom.Pick(new[] { "GasLeak", "AnomalySpawn", "SolarFlare" }));
    }

    internal bool LoadOutpost(OutpostEnrollmentComponent rule, MapCoordinates origin)
    {
        var angle = RobustRandom.NextFloat(0, MathF.Tau);
        var offset = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * RobustRandom.NextFloat(1000, 2000);
        if (!_loader.TryLoadGrid(origin.MapId, MapPath, out var grid, offset: origin.Position + offset))
            return false;

        var query = EntityQueryEnumerator<OutpostSeatComponent, TransformComponent>();
        while (query.MoveNext(out var id, out _, out var transform))
        {
            if (transform.GridUid == grid.Value.Owner)
                rule.Seats.Add(id);
        }
        if (rule.Seats.Count < TeamSize)
        {
            QueueDel(grid.Value.Owner);
            rule.Seats.Clear();
            return false;
        }

        RobustRandom.Shuffle(rule.Seats);
        rule.Grid = grid.Value.Owner;
        return true;
    }

    private void OnLocation(Entity<OutpostEnrollmentComponent> ent, ref AntagSelectLocationEvent args)
    {
        if (ent.Comp.Seats.Count == 0 || ent.Comp.Grid is not { } home || ent.Comp.Station is not { } station)
            return;

        var seat = ent.Comp.Seats[^1];
        ent.Comp.Seats.RemoveAt(ent.Comp.Seats.Count - 1);
        args.Coordinates.Add(_transform.GetMapCoordinates(seat));
        var agent = EnsureComp<OutpostAgentComponent>(args.Entity);
        agent.Home = home;
        agent.Station = station;
    }

    private void OnHeard(Entity<OutpostAgentComponent> ent, ref HeadsetRadioReceiveRelayEvent args)
    {
        if (!RecordTransmission(ent, args.RelayedEvent.MessageSource))
            return;

        if (TryComp<ActorComponent>(ent.Owner, out var actor))
            ChatManager.DispatchServerMessage(actor.PlayerSession, Loc.GetString("outpost-intercepted"));
    }

    internal bool RecordTransmission(Entity<OutpostAgentComponent> agent, EntityUid source)
    {
        if (agent.Comp.Intercepted || TerminatingOrDeleted(source) || agent.Owner == source ||
            Transform(agent.Owner).GridUid != agent.Comp.Home ||
            StationSystem.GetOwningStation(source) != agent.Comp.Station)
            return false;

        agent.Comp.Intercepted = true;
        return true;
    }

    private void OnProgress(Entity<OutpostConditionComponent> ent, ref ObjectiveGetProgressEvent args)
    {
        args.Progress = 0f;
        if (args.Mind.OwnedEntity is not { } body || !TryComp<OutpostAgentComponent>(body, out var agent) ||
            !agent.Intercepted || _mind.IsCharacterDeadIc(args.Mind))
            return;

        args.Progress = Transform(body).GridUid == agent.Home ? 1f : 0.5f;
    }

    protected override void Ended(EntityUid uid, OutpostEnrollmentComponent component, GameRuleComponent rule,
        GameRuleEndedEvent args)
    {
        component.Deadline = null;
        component.Enrolled.Clear();
        base.Ended(uid, component, rule, args);
    }

    protected override void AppendRoundEndText(EntityUid uid, OutpostEnrollmentComponent component,
        GameRuleComponent gameRule, ref RoundEndTextAppendEvent args)
    {
        var team = _antags.GetAntagIdentifiers(uid);
        if (team.Count == 0)
            return;

        var names = team.Select(entry => $"{entry.Item3} ({entry.Item2.UserName})");
        args.AddLine(Loc.GetString("outpost-roundend", ("agents", string.Join(", ", names))));
    }
}
