// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Goobstation.Shared.Mind.Components;
using Content.Pirate.Server.GameTicking.Rules.Components;
using Content.Server.Antag;
using Content.Server.Antag.Components;
using Content.Server.Bed.Cryostorage;
using Content.Server.Cloning.Components;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Rules;
using Content.Server.Preferences.Managers;
using Content.Server.RoundEnd;
using Content.Server.Station.Systems;
using Content.Server.StationEvents;
using Content.Server.StationEvents.Components;
using Content.Shared.Antag;
using Content.Shared.Bed.Cryostorage;
using Content.Shared.Destructible.Thresholds;
using Content.Shared.EntityTable;
using Content.Shared.EntityTable.EntitySelectors;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Content.Shared.Ghost;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Mindshield.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Preferences;
using Content.Shared.Random.Helpers;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Content.Shared.Whitelist;
using Robust.Server.Player;
using Robust.Shared.Enums;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Pirate.Server.GameTicking.Rules;

public sealed partial class DynamicModeSystem : GameRuleSystem<DynamicModeComponent>
{
    [Dependency] private AntagSelectionSystem _antag = default!;
    [Dependency] private CryostorageSystem _cryostorage = default!;
    [Dependency] private EventManagerSystem _events = default!;
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IServerPreferencesManager _prefs = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private RoundEndSystem _roundEnd = default!;
    [Dependency] private SharedJobSystem _jobs = default!;
    [Dependency] private SharedMindSystem _mind = default!;
    [Dependency] private SharedRoleSystem _roles = default!;
    [Dependency] private StationJobsSystem _stationJobs = default!;

    private static readonly ProtoId<DepartmentPrototype> SecurityDepartment = "Security";
    private static readonly ProtoId<DepartmentPrototype> MedicalDepartment = "Medical";
    private static readonly ProtoId<DepartmentPrototype> CommandDepartment = "Command";

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnPlayerSpawnComplete);
        InitializeMindshield();
    }

    // Maps and added rules can load before the lobby countdown ends, so the draft waits for Started to see the final ready list.
    protected override void Started(EntityUid uid, DynamicModeComponent component, GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);

        component.NextPurchase = Timing.CurTime + component.FirstPurchase;
        component.NextMedium = Timing.CurTime + RollMinutes(component.FirstMediumMinutes);
        component.NextHeavy = Timing.CurTime + RollMinutes(component.FirstHeavyMinutes);

        if (GameTicker.RunLevel != GameRunLevel.PreRoundLobby)
            return;

        var ready = GetReadySessions();
        var jobs = ForecastJobs(ready);
        var crew = CountCrew(ready.Count, jobs.Values.ToList());
        component.Budget = DynamicModeMath.StartingBudget(component, crew);

        // Drafted players lose access to security and command jobs, so the staff that the draft relies on stays out of it.
        var reserved = _antag.GetPreSelectedAntagSessions();
        reserved.UnionWith(ready.Where(s => jobs.TryGetValue(s.UserId, out var job)
                                            && (IsInDepartment(SecurityDepartment, job) || IsInDepartment(CommandDepartment, job))));
        var draftable = ready.Where(s => !reserved.Contains(s)).ToList();
        var leaders = ready.Where(s => jobs.TryGetValue(s.UserId, out var job)
                                       && IsInDepartment(CommandDepartment, job)
                                       && _proto.Index(job).CanBeAntag).ToList();

        var picks = TryStartTeam(component, crew, draftable, out var team)
            ? $"{team.Id} (team)"
            : DraftAntags(component, crew, draftable, leaders);

        var message = $"Dynamic: {crew.Players} ready, {crew.Security} security, {crew.Medical} medical, "
                      + $"{crew.Command} command, budget {component.Budget:0}: {picks}";
        Log.Info(message);
        ChatManager.SendAdminAnnouncement(message);
    }

    protected override void ActiveTick(EntityUid uid, DynamicModeComponent component, GameRuleComponent gameRule, float frameTime)
    {
        base.ActiveTick(uid, component, gameRule, frameTime);

        var now = Timing.CurTime;
        var purchase = now >= component.NextPurchase;
        var medium = now >= component.NextMedium;
        var heavy = now >= component.NextHeavy;
        if (!purchase && !medium && !heavy)
            return;

        if (purchase)
            component.NextPurchase = now + component.PurchaseInterval;
        if (medium)
            component.NextMedium = now + RollMinutes(component.MediumIntervalMinutes);
        if (heavy)
            component.NextHeavy = now + RollMinutes(component.HeavyIntervalMinutes);

        if (GameTicker.RunLevel != GameRunLevel.InRound || _roundEnd.IsRoundEndRequested())
            return;

        var living = GetLivingCrew(out var jobs);
        var crew = CountCrew(living.Count, jobs);

        ReleaseEmptyRules(component);

        if (purchase)
            TryPurchase(component, crew, living);
        if (medium)
            TryMediumThreat(component, crew);
        if (heavy)
            TryHeavyThreat(component, crew);
    }

    private void OnPlayerSpawnComplete(PlayerSpawnCompleteEvent args)
    {
        if (!args.LateJoin || args.JobId == null)
            return;

        var query = QueryActiveRules();
        while (query.MoveNext(out _, out _, out var mode, out _))
        {
            mode.Budget += 1f;
        }
    }

    #region Roundstart

    private bool TryStartTeam(DynamicModeComponent mode, DynamicCrew crew, List<ICommonSession> draftable, out EntProtoId team)
    {
        team = default;
        if (!RobustRandom.Prob(mode.TeamChance))
            return false;

        var options = mode.Teams
            .Where(t => crew.Players >= t.MinPlayers
                        && crew.Security >= t.MinSecurity
                        && crew.Command >= t.MinCommand
                        && CanStaffTeam(t, draftable))
            .ToDictionary(t => t.Rule, t => t.Weight);
        if (options.Count == 0)
            return false;

        team = RobustRandom.Pick(options);
        var rule = AddModeRule(team);
        mode.TeamRule = rule;
        if (TryComp<AntagSelectionComponent>(rule, out var selection))
            PreselectTeam((rule, selection), draftable, crew.Players);

        GameTicker.StartGameRule(rule);
        return true;
    }

    private bool CanStaffTeam(DynamicTeamEntry team, List<ICommonSession> sessions)
    {
        var definitions = GetSelection(team.Rule)?.Definitions;
        return definitions is { Count: > 0 }
               && sessions.Count(s => definitions.Any(d => _antag.ValidAntagPreference(s, d.PrefRoles))) >= team.MinCandidates
               && StaffTeam(definitions, sessions) != null;
    }

    // Finds a separate player for every mandatory place. Fallback roles do not count: assignment only accepts preferred ones.
    private Dictionary<ICommonSession, int>? StaffTeam(List<AntagSelectionDefinition> definitions, List<ICommonSession> sessions)
    {
        var staffed = new Dictionary<ICommonSession, int>();
        for (var i = 0; i < definitions.Count; i++)
        {
            for (var place = 0; place < definitions[i].Min; place++)
            {
                if (!TryStaff(i, new HashSet<ICommonSession>()))
                    return null;
            }
        }

        return staffed;

        bool TryStaff(int index, HashSet<ICommonSession> visited)
        {
            foreach (var session in sessions)
            {
                if (!_antag.ValidAntagPreference(session, definitions[index].PrefRoles) || !visited.Add(session))
                    continue;

                if (staffed.TryGetValue(session, out var other) && !TryStaff(other, visited))
                    continue;

                staffed[session] = index;
                return true;
            }

            return false;
        }
    }

    private void PreselectTeam(Entity<AntagSelectionComponent> rule, List<ICommonSession> draftable, int players)
    {
        var definitions = rule.Comp.Definitions;
        var sessions = ShuffleWeighted(draftable);
        if (StaffTeam(definitions, sessions) is not { } staffed)
            return;

        var targets = definitions.Select(d => _antag.GetTargetAntagCount(rule, players, d)).ToList();
        for (var i = 0; i < definitions.Count; i++)
        {
            var def = definitions[i];
            var picked = staffed.Where(p => p.Value == i).Select(p => p.Key).ToHashSet();
            foreach (var session in sessions)
            {
                if (picked.Count >= targets[i])
                    break;

                if (_antag.ValidAntagPreference(session, def.PrefRoles) && staffed.TryAdd(session, i))
                    picked.Add(session);
            }

            // Otherwise the rule would fill the missing places from the reserved staff.
            if (picked.Count < targets[i] || !def.LateJoinAdditional)
                def.Min = def.Max = picked.Count;

            definitions[i] = def;
            Preselect(rule.Comp, def, picked);
        }
    }

    private static void Preselect(AntagSelectionComponent selection, AntagSelectionDefinition def, HashSet<ICommonSession> sessions)
    {
        selection.PreSelectedSessions[def] = sessions;
        if (selection.SelectionTime == AntagSelectionTime.PostPlayerSpawn)
            selection.SelectionTime = AntagSelectionTime.IntraPlayerSpawn;
    }

    private string DraftAntags(DynamicModeComponent mode,
        DynamicCrew crew,
        List<ICommonSession> draftable,
        List<ICommonSession> leaders)
    {
        var cap = DynamicModeMath.AntagCap(mode, crew.Players);
        var typeCount = RollTypeCount(mode);
        var remaining = mode.Budget;
        var counts = new Dictionary<DynamicAntagEntry, int>();
        var candidates = mode.Antags
            .Where(a => crew.Players >= a.MinPlayers && crew.Security >= a.MinSecurity)
            .ToDictionary(a => a, a => GetCandidates(a.Rule, a.AllowMindshield ? leaders : draftable));
        var pool = candidates.Where(c => c.Value.Count > 0).ToDictionary(c => c.Key, c => c.Key.Weight);

        while (counts.Count < typeCount && counts.Count < cap)
        {
            var affordable = pool.Where(p => p.Key.Cost <= remaining).ToDictionary(p => p.Key, p => p.Value);
            if (affordable.Count == 0)
                break;

            var pick = RobustRandom.Pick(affordable);
            pool.Remove(pick);
            counts[pick] = 1;
            remaining -= pick.Cost;
        }

        while (counts.Values.Sum() < cap)
        {
            var affordable = counts
                .Where(c => c.Key.Cost <= remaining && c.Value < Math.Min(c.Key.Max, candidates[c.Key].Count))
                .ToDictionary(c => c.Key, c => c.Key.PurchaseWeight);
            if (affordable.Count == 0)
                break;

            var pick = RobustRandom.Pick(affordable);
            counts[pick]++;
            remaining -= pick.Cost;
        }

        var taken = new HashSet<ICommonSession>();
        var started = new List<string>();
        foreach (var (entry, count) in counts)
        {
            var free = candidates[entry].Where(s => !taken.Contains(s)).ToList();
            var picked = ShuffleWeighted(free).Take(count).ToHashSet();
            if (picked.Count == 0)
                continue;

            taken.UnionWith(picked);
            var rule = AddDraftedRule(mode, entry, picked.Count);
            // Agents are chosen among heads of staff after they spawn.
            if (!entry.AllowMindshield && TryComp<AntagSelectionComponent>(rule, out var selection))
                Preselect(selection, selection.Definitions[0], picked);

            GameTicker.StartGameRule(rule);
            started.Add($"{entry.Rule.Id} x{picked.Count}");
        }

        mode.DraftLater = typeCount > 0 && started.Count == 0;
        return started.Count == 0 ? "none" : string.Join(", ", started);
    }

    private EntityUid AddDraftedRule(DynamicModeComponent mode, DynamicAntagEntry entry, int count)
    {
        var rule = AddModeRule(entry.Rule, entry.AllowMindshield);
        if (!TryComp<AntagSelectionComponent>(rule, out var selection) || selection.Definitions.Count == 0)
            return rule;

        var def = selection.Definitions[0];
        def.Min = def.Max = count;
        // Unfilled slots return to the budget and are bought again later, so late joins must not fill them too.
        def.LateJoinAdditional = false;
        selection.Definitions[0] = def;
        mode.Drafted[rule] = entry;
        if (entry.RemovedByMindshield)
            EnsureComp<DynamicRoleGrantsComponent>(rule);

        return rule;
    }

    private EntityUid AddModeRule(EntProtoId rule, bool allowMindshield = false)
    {
        var uid = GameTicker.AddGameRule(rule);
        // The mode checks its own staffing minimums; the rule's minimum counts everyone connected.
        if (TryComp<GameRuleComponent>(uid, out var gameRule))
            gameRule.MinPlayers = 0;

        if (!allowMindshield && TryComp<AntagSelectionComponent>(uid, out var selection))
            ExcludeMindshielded(selection);

        return uid;
    }

    private static void ExcludeMindshielded(AntagSelectionComponent selection)
    {
        for (var i = 0; i < selection.Definitions.Count; i++)
        {
            var def = selection.Definitions[i];
            def.Blacklist = new EntityWhitelist
            {
                Components = [.. def.Blacklist?.Components ?? [], "MindShield"],
                Tags = def.Blacklist?.Tags,
                Sizes = def.Blacklist?.Sizes,
            };
            selection.Definitions[i] = def;
        }
    }

    private int RollTypeCount(DynamicModeComponent mode)
    {
        var weights = new Dictionary<int, float>();
        for (var i = 0; i < mode.TypeCountWeights.Count; i++)
        {
            weights[i] = mode.TypeCountWeights[i];
        }

        return weights.Count == 0 ? 0 : RobustRandom.Pick(weights);
    }

    private AntagSelectionComponent? GetSelection(EntProtoId rule)
    {
        return _proto.TryIndex(rule, out var proto)
               && proto.TryComp<AntagSelectionComponent>(out var selection, EntityManager.ComponentFactory)
            ? selection
            : null;
    }

    private List<ICommonSession> GetCandidates(EntProtoId rule, List<ICommonSession> sessions)
    {
        var definitions = GetSelection(rule)?.Definitions;
        return definitions is { Count: > 0 }
            ? sessions.Where(s => _antag.ValidAntagPreference(s, definitions[0].PrefRoles)).ToList()
            : new List<ICommonSession>();
    }

    private List<ICommonSession> ShuffleWeighted(List<ICommonSession> sessions)
    {
        var weights = _antag.ToWeightsDict(sessions);
        var shuffled = new List<ICommonSession>();
        while (weights.Count > 0)
        {
            shuffled.Add(RobustRandom.PickAndTake(weights));
        }

        return shuffled;
    }

    private List<ICommonSession> GetReadySessions()
    {
        var ready = new List<ICommonSession>();
        foreach (var (userId, status) in GameTicker.PlayerGameStatuses)
        {
            if (status == PlayerGameStatus.ReadyToPlay && _players.TryGetSessionById(userId, out var session))
                ready.Add(session);
        }

        return ready;
    }

    // Runs the real job assignment without applying it, so several applicants for one place count once.
    private Dictionary<NetUserId, ProtoId<JobPrototype>> ForecastJobs(List<ICommonSession> sessions)
    {
        var jobs = new Dictionary<NetUserId, ProtoId<JobPrototype>>();
        var stations = GameTicker.GetSpawnableStations();
        if (stations.Count == 0)
            return jobs;

        var profiles = new Dictionary<NetUserId, HumanoidCharacterProfile>();
        foreach (var session in sessions)
        {
            if (_prefs.TryGetCachedPreferences(session.UserId, out var prefs)
                && prefs.SelectedCharacter is HumanoidCharacterProfile profile)
                profiles[session.UserId] = profile;
        }

        foreach (var (user, (job, _)) in _stationJobs.AssignJobs(profiles, stations))
        {
            if (job is { } jobId)
                jobs[user] = jobId;
        }

        return jobs;
    }

    #endregion

    #region Midround

    // A team or heavy threat that nobody received must not block the rest of the round.
    private void ReleaseEmptyRules(DynamicModeComponent mode)
    {
        if (mode.TeamRule is { } team && FoundNobody(team))
        {
            mode.TeamRule = null;
            mode.DraftLater = true;
        }

        if (mode.HeavyRule is { } heavy && FoundNobody(heavy))
            mode.HeavyRule = null;
    }

    private bool FoundNobody(EntityUid rule)
    {
        return TryComp<AntagSelectionComponent>(rule, out var selection)
               && selection.AssignmentComplete
               && selection.AssignedMinds.Count == 0
               && selection.Definitions.All(d => d.SpawnerPrototype == null);
    }

    private void TryPurchase(DynamicModeComponent mode, DynamicCrew crew, List<ICommonSession> living)
    {
        if (mode.TeamRule != null)
            return;

        if (mode.DraftLater)
        {
            TryDraftLater(mode, crew, living);
            return;
        }

        if (mode.Drafted.Count == 0)
            return;

        var budget = mode.Budget - CountDeparted();
        var antags = 0;
        var options = new Dictionary<EntityUid, float>();
        var counts = new Dictionary<EntityUid, int>();
        foreach (var (rule, entry) in mode.Drafted)
        {
            var count = CountAssigned(rule);
            counts[rule] = count;
            antags += count;
            budget -= count * entry.Cost;
        }

        if (antags >= DynamicModeMath.AntagCap(mode, crew.Players))
            return;

        foreach (var (rule, entry) in mode.Drafted)
        {
            if (counts[rule] < entry.Max
                && entry.Cost <= budget
                && crew.Security >= entry.MinSecurity
                && GameTicker.IsGameRuleActive(rule))
                options[rule] = entry.PurchaseWeight;
        }

        while (options.Count > 0)
        {
            var rule = RobustRandom.PickAndTake(options);
            if (!TryAssign(rule, living))
                continue;

            var entry = mode.Drafted[rule];
            Log.Info($"Dynamic bought {entry.Rule.Id}, {budget - entry.Cost:0} budget left");
            return;
        }
    }

    private void TryDraftLater(DynamicModeComponent mode, DynamicCrew crew, List<ICommonSession> living)
    {
        var budget = mode.Budget - CountDeparted();
        var options = mode.Antags
            .Where(a => crew.Players >= a.MinPlayers
                        && crew.Security >= a.MinSecurity
                        && a.Cost <= budget
                        && GetSelection(a.Rule) is { Definitions.Count: > 0 } selection
                        && living.Any(s => IsEligible(s, selection, selection.Definitions[0], a.AllowMindshield)))
            .ToDictionary(a => a, a => a.Weight);
        if (options.Count == 0)
            return;

        var entry = RobustRandom.Pick(options);
        var rule = AddDraftedRule(mode, entry, 1);
        if (TryComp<GameRuleComponent>(rule, out var gameRule))
            gameRule.Delay = null;
        // The mode assigns the role itself.
        if (TryComp<AntagSelectionComponent>(rule, out var ruleSelection))
            ruleSelection.AssignmentComplete = true;

        GameTicker.StartGameRule(rule);
        if (!TryAssign(rule, living))
        {
            mode.Drafted.Remove(rule);
            GameTicker.EndGameRule(rule);
            return;
        }

        mode.DraftLater = false;
        Log.Info($"Dynamic drafted {entry.Rule.Id} mid-round, {budget - entry.Cost:0} budget left");
    }

    private bool TryAssign(EntityUid rule, List<ICommonSession> living)
    {
        if (!TryComp<AntagSelectionComponent>(rule, out var selection) || selection.Definitions.Count == 0)
            return false;

        var def = selection.Definitions[0];
        var pool = _antag.GetPlayerPool((rule, selection), living.Where(IsInOwnBody).ToList(), def);
        while (pool.TryPickAndTake(RobustRandom, out var session))
        {
            if (_antag.TryMakeAntag((rule, selection), session, def))
                return true;
        }

        return false;
    }

    private bool IsEligible(ICommonSession session,
        AntagSelectionComponent selection,
        AntagSelectionDefinition def,
        bool allowMindshield = false)
    {
        return session.Status == SessionStatus.InGame
               && IsInOwnBody(session)
               && (allowMindshield || !HasComp<MindShieldComponent>(session.AttachedEntity))
               && _antag.ValidAntagPreference(session, def.PrefRoles)
               && _antag.IsSessionValid((EntityUid.Invalid, selection), session, def)
               && _antag.IsEntityValid(session.AttachedEntity, def);
    }

    // Making a visitor (such as an arena avatar) an antagonist would detach the player from their real body.
    private bool IsInOwnBody(ICommonSession session)
    {
        return session.AttachedEntity is { } body
               && _mind.TryGetMind(session, out _, out var mind)
               && mind.OwnedEntity == body;
    }

    private int CountAssigned(EntityUid rule)
    {
        return _antag.GetAntagMinds(rule).Count(mind => !LeftThroughCryo(mind));
    }

    // Frees the place only once nobody can come back over the cap: the body is stored, its mind has left and no clone waits.
    private bool LeftThroughCryo(Entity<MindComponent> mind)
    {
        return GetStoredBody(mind) is { } body
               && mind.Comp.OwnedEntity != body
               && !HasPendingClone(mind);
    }

    private EntityUid? GetStoredBody(Entity<MindComponent> mind)
    {
        return CompOrNull<MindLastMobComponent>(mind)?.LastMob is { } body
               && HasComp<CryostorageContainedComponent>(body)
               && _cryostorage.IsInPausedMap(body)
            ? body
            : null;
    }

    private bool HasPendingClone(Entity<MindComponent> mind)
    {
        var query = AllEntityQuery<BeingClonedComponent, MindContainerComponent>();
        while (query.MoveNext(out _, out var clone, out var container))
        {
            if (clone.Mind == mind.Comp && !container.HasMind)
                return true;
        }

        return false;
    }

    private int CountDeparted()
    {
        var count = 0;
        var query = AllEntityQuery<MindComponent>();
        while (query.MoveNext(out var uid, out var mind))
        {
            if (GetStoredBody((uid, mind)) != null && !HasPendingClone((uid, mind)))
                count++;
        }

        return count;
    }

    private void TryMediumThreat(DynamicModeComponent mode, DynamicCrew crew)
    {
        if (!RobustRandom.Prob(mode.MediumChance))
            return;

        var weights = GetThreatWeights(mode, mode.MediumThreats, crew);
        if (weights.Count > 0)
            RunThreat(mode, RobustRandom.Pick(weights));
    }

    private void TryHeavyThreat(DynamicModeComponent mode, DynamicCrew crew)
    {
        if (mode.TeamRule != null || mode.HeavyRule != null || crew.Security < mode.HeavyMinSecurity)
            return;

        var weights = GetThreatWeights(mode, mode.HeavyThreats, crew);
        if (weights.Count == 0)
            return;

        var staffing = weights.Values.Sum() / weights.Keys.Sum(t => t.Weight);
        if (!RobustRandom.Prob(Math.Clamp(mode.HeavyChance * staffing, 0f, 1f)))
            return;

        mode.HeavyRule = RunThreat(mode, RobustRandom.Pick(weights));
    }

    private Dictionary<DynamicThreatEntry, float> GetThreatWeights(DynamicModeComponent mode,
        List<DynamicThreatEntry> threats,
        DynamicCrew crew)
    {
        var elapsed = GameTicker.RoundDuration();
        var ghosts = CountGhosts();
        var antags = CountLivingAntags();
        return threats
            .Where(t => !mode.UsedThreats.Contains(t.Rule)
                        && elapsed >= t.Earliest
                        && ghosts >= t.Ghosts
                        && ConditionsMet(t)
                        && CanRunThreat(t.Rule))
            .ToDictionary(t => t, t => DynamicModeMath.ThreatWeight(mode, t, crew, antags));
    }

    private bool ConditionsMet(DynamicThreatEntry threat)
    {
        var root = new NoneSelector();
        var ctx = new EntityTableContext();
        return threat.Conditions.All(c => c.Evaluate(root, EntityManager, _proto, ctx));
    }

    private bool CanRunThreat(EntProtoId rule)
    {
        if (!_proto.TryIndex(rule, out var proto) || GameTicker.IsGameRuleActive(rule.Id))
            return false;

        if (proto.TryComp<StationEventComponent>(out var station, EntityManager.ComponentFactory)
            && (!_events.EventsEnabled
                || station.MaxOccurrences is { } max
                && GameTicker.AllPreviousGameRules.Count(r => r.Item2 == rule.Id) >= max))
            return false;

        // Without a ghost role to fall back to, the rule needs somebody on board to pick.
        return GetSelection(rule) is not { } selection
               || selection.Definitions.All(d => !d.PickPlayer
                                                 || d.SpawnerPrototype != null
                                                 || _players.Sessions.Any(s => IsEligible(s, selection, d)));
    }

    private EntityUid RunThreat(DynamicModeComponent mode, DynamicThreatEntry threat)
    {
        mode.UsedThreats.Add(threat.Rule);
        var rule = AddModeRule(threat.Rule);
        // Station events start themselves after their own announcement delay.
        if (!HasComp<StationEventComponent>(rule))
            GameTicker.StartGameRule(rule);

        return rule;
    }

    private List<ICommonSession> GetLivingCrew(out List<ProtoId<JobPrototype>> jobs)
    {
        jobs = new List<ProtoId<JobPrototype>>();
        var living = new List<ICommonSession>();
        foreach (var session in _players.Sessions)
        {
            if (!TryGetLivingMind(session, out var mind)
                || _mind.IsCharacterDeadIc(mind)
                || !_jobs.MindTryGetJobId(mind, out var job)
                || job is not { } jobId)
                continue;

            living.Add(session);
            jobs.Add(jobId);
        }

        return living;
    }

    // Uses the owned body, because the attached one can be an arena avatar or another visited entity.
    private bool TryGetLivingMind(ICommonSession session, out Entity<MindComponent> mind)
    {
        mind = default;
        if (session.Status != SessionStatus.InGame
            || !_mind.TryGetMind(session, out var mindId, out var mindComp)
            || mindComp.OwnedEntity is not { } body
            || !_mobState.IsAlive(body))
            return false;

        mind = (mindId, mindComp);
        return true;
    }

    private int CountGhosts()
    {
        return _players.Sessions.Count(s => s.Status == SessionStatus.InGame
                                            && TryComp<GhostComponent>(s.AttachedEntity, out var ghost)
                                            && ghost.CanTakeGhostRoles);
    }

    private int CountLivingAntags()
    {
        return _players.Sessions.Count(s => TryGetLivingMind(s, out var mind) && _roles.MindIsAntagonist(mind));
    }

    #endregion

    private DynamicCrew CountCrew(int players, List<ProtoId<JobPrototype>> jobs)
    {
        return new DynamicCrew(players,
            CountDepartment(SecurityDepartment, jobs),
            CountDepartment(MedicalDepartment, jobs),
            CountDepartment(CommandDepartment, jobs));
    }

    private int CountDepartment(ProtoId<DepartmentPrototype> department, List<ProtoId<JobPrototype>> jobs)
    {
        return jobs.Count(job => IsInDepartment(department, job));
    }

    private bool IsInDepartment(ProtoId<DepartmentPrototype> department, ProtoId<JobPrototype> job)
    {
        return _proto.Index(department).Roles.Contains(job);
    }

    private TimeSpan RollMinutes(MinMax minutes)
    {
        return TimeSpan.FromMinutes(minutes.Next(RobustRandom));
    }
}
