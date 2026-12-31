// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Goobstation.Shared.Mind.Components;
using Content.Pirate.Server.GameTicking.Rules.Components;
using Content.Server.Antag;
using Content.Server.Antag.Components;
using Content.Server.Bed.Cryostorage;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Rules;
using Content.Server.Preferences.Managers;
using Content.Server.RoundEnd;
using Content.Server.StationEvents.Components;
using Content.Shared.Bed.Cryostorage;
using Content.Shared.Destructible.Thresholds;
using Content.Shared.EntityTable;
using Content.Shared.EntityTable.EntitySelectors;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Content.Shared.Ghost;
using Content.Shared.Mind;
using Content.Shared.Mindshield.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Preferences;
using Content.Shared.Random.Helpers;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Content.Shared.Whitelist;
using Robust.Server.Player;
using Robust.Shared.Enums;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Pirate.Server.GameTicking.Rules;

public sealed partial class DynamicModeSystem : GameRuleSystem<DynamicModeComponent>
{
    [Dependency] private AntagSelectionSystem _antag = default!;
    [Dependency] private CryostorageSystem _cryostorage = default!;
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IServerPreferencesManager _prefs = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private RoundEndSystem _roundEnd = default!;
    [Dependency] private SharedJobSystem _jobs = default!;
    [Dependency] private SharedMindSystem _mind = default!;
    [Dependency] private SharedRoleSystem _roles = default!;

    private static readonly ProtoId<DepartmentPrototype> SecurityDepartment = "Security";
    private static readonly ProtoId<DepartmentPrototype> MedicalDepartment = "Medical";
    private static readonly ProtoId<DepartmentPrototype> CommandDepartment = "Command";

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnPlayerSpawnComplete);
        SubscribeLocalEvent<MindShieldComponent, ComponentInit>(OnMindshieldInit);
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
        var crew = CountCrew(ready.Count, GetPreferredJobs(ready));
        component.Budget = DynamicModeMath.StartingBudget(component, crew);

        var picks = TryStartTeam(component, crew, ready, out var team)
            ? $"{team.Id} (team)"
            : DraftAntags(component, crew, ready);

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

    private bool TryStartTeam(DynamicModeComponent mode, DynamicCrew crew, List<ICommonSession> ready, out EntProtoId team)
    {
        team = default;
        if (!RobustRandom.Prob(mode.TeamChance))
            return false;

        var options = mode.Teams
            .Where(t => crew.Players >= t.MinPlayers
                        && crew.Security >= t.MinSecurity
                        && crew.Command >= t.MinCommand
                        && CountCandidates(t.Rule, ready) >= t.MinCandidates)
            .ToDictionary(t => t.Rule, t => t.Weight);
        if (options.Count == 0)
            return false;

        team = RobustRandom.Pick(options);
        mode.TeamRound = true;
        GameTicker.StartGameRule(AddModeRule(team));
        return true;
    }

    private string DraftAntags(DynamicModeComponent mode, DynamicCrew crew, List<ICommonSession> ready)
    {
        var cap = DynamicModeMath.AntagCap(mode, crew.Players);
        var typeCount = RollTypeCount(mode);
        var remaining = mode.Budget;
        var counts = new Dictionary<DynamicAntagEntry, int>();
        var pool = mode.Antags
            .Where(a => crew.Players >= a.MinPlayers
                        && crew.Security >= a.MinSecurity
                        && CountCandidates(a.Rule, ready) > 0)
            .ToDictionary(a => a, a => a.Weight);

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
                .Where(c => c.Key.Cost <= remaining && c.Value < c.Key.Max)
                .ToDictionary(c => c.Key, c => c.Key.PurchaseWeight);
            if (affordable.Count == 0)
                break;

            var pick = RobustRandom.Pick(affordable);
            counts[pick]++;
            remaining -= pick.Cost;
        }

        foreach (var (entry, count) in counts)
        {
            StartDraftedAntag(mode, entry, count);
        }

        return counts.Count == 0
            ? "none"
            : string.Join(", ", counts.Select(c => $"{c.Key.Rule.Id} x{c.Value}"));
    }

    private void StartDraftedAntag(DynamicModeComponent mode, DynamicAntagEntry entry, int count)
    {
        var rule = AddModeRule(entry.Rule, entry.AllowMindshield);
        if (TryComp<AntagSelectionComponent>(rule, out var selection) && selection.Definitions.Count > 0)
        {
            var def = selection.Definitions[0];
            def.Min = def.Max = count;
            // Unfilled slots return to the budget and are bought again later, so late joins must not fill them too.
            def.LateJoinAdditional = false;
            selection.Definitions[0] = def;
            mode.Drafted[rule] = entry;
        }

        GameTicker.StartGameRule(rule);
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

    private int CountCandidates(EntProtoId rule, List<ICommonSession> sessions)
    {
        if (!_proto.TryIndex(rule, out var proto)
            || !proto.TryComp<AntagSelectionComponent>(out var selection, EntityManager.ComponentFactory))
            return 0;

        return sessions.Count(s => selection.Definitions.Any(d =>
            _antag.ValidAntagPreference(s, d.PrefRoles) || _antag.ValidAntagPreference(s, d.FallbackRoles)));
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

    private List<ProtoId<JobPrototype>> GetPreferredJobs(List<ICommonSession> sessions)
    {
        var jobs = new List<ProtoId<JobPrototype>>();
        foreach (var session in sessions)
        {
            if (!_prefs.TryGetCachedPreferences(session.UserId, out var prefs)
                || prefs.SelectedCharacter is not HumanoidCharacterProfile profile)
                continue;

            var wanted = profile.JobPriorities.Where(p => p.Value > JobPriority.Never).ToList();
            if (wanted.Count > 0)
                jobs.Add(wanted.MaxBy(p => (p.Value, _proto.Index(p.Key).Weight)).Key);
        }

        return jobs;
    }

    #endregion

    #region Midround

    private void TryPurchase(DynamicModeComponent mode, DynamicCrew crew, List<ICommonSession> living)
    {
        if (mode.TeamRound || mode.Drafted.Count == 0)
            return;

        var budget = mode.Budget - CountCryosleepers();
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

    private bool TryAssign(EntityUid rule, List<ICommonSession> living)
    {
        if (!TryComp<AntagSelectionComponent>(rule, out var selection) || selection.Definitions.Count == 0)
            return false;

        var def = selection.Definitions[0];
        // Job blacklists are only enforced while roundstart jobs are assigned.
        var candidates = living.Where(s => !IsJobBlacklisted(s, def)).ToList();
        var pool = _antag.GetPlayerPool((rule, selection), candidates, def);
        while (pool.TryPickAndTake(RobustRandom, out var session))
        {
            if (_antag.TryMakeAntag((rule, selection), session, def))
                return true;
        }

        return false;
    }

    private bool IsJobBlacklisted(ICommonSession session, AntagSelectionDefinition def)
    {
        return def.JobBlacklist is { } blacklist
               && _mind.TryGetMind(session, out var mind, out _)
               && _jobs.MindTryGetJobId(mind, out var job)
               && job is { } jobId
               && blacklist.Contains(jobId);
    }

    private int CountAssigned(EntityUid rule)
    {
        return _antag.GetAntagMinds(rule).Count(mind => !LeftThroughCryo(mind));
    }

    // Frees the place only once the body is stored and its mind has left, so nobody can come back over the cap.
    private bool LeftThroughCryo(Entity<MindComponent> mind)
    {
        return CompOrNull<MindLastMobComponent>(mind)?.LastMob is { } body
               && mind.Comp.OwnedEntity != body
               && HasComp<CryostorageContainedComponent>(body)
               && _cryostorage.IsInPausedMap(body);
    }

    private int CountCryosleepers()
    {
        var count = 0;
        var query = AllEntityQuery<CryostorageContainedComponent>();
        while (query.MoveNext(out var uid, out var contained))
        {
            if (contained.UserId != null && _cryostorage.IsInPausedMap(uid))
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
        if (mode.TeamRound || mode.HeavyUsed || crew.Security < mode.HeavyMinSecurity)
            return;

        var weights = GetThreatWeights(mode, mode.HeavyThreats, crew);
        if (weights.Count == 0)
            return;

        var staffing = weights.Values.Sum() / weights.Keys.Sum(t => t.Weight);
        if (!RobustRandom.Prob(Math.Clamp(mode.HeavyChance * staffing, 0f, 1f)))
            return;

        mode.HeavyUsed = true;
        RunThreat(mode, RobustRandom.Pick(weights));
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
                        && ConditionsMet(t))
            .ToDictionary(t => t, t => DynamicModeMath.ThreatWeight(mode, t, crew, antags));
    }

    private bool ConditionsMet(DynamicThreatEntry threat)
    {
        var root = new NoneSelector();
        var ctx = new EntityTableContext();
        return threat.Conditions.All(c => c.Evaluate(root, EntityManager, _proto, ctx));
    }

    private void RunThreat(DynamicModeComponent mode, DynamicThreatEntry threat)
    {
        mode.UsedThreats.Add(threat.Rule);
        var rule = AddModeRule(threat.Rule);
        // Station events start themselves after their own announcement delay.
        if (!HasComp<StationEventComponent>(rule))
            GameTicker.StartGameRule(rule);
    }

    private List<ICommonSession> GetLivingCrew(out List<ProtoId<JobPrototype>> jobs)
    {
        jobs = new List<ProtoId<JobPrototype>>();
        var living = new List<ICommonSession>();
        foreach (var session in _players.Sessions)
        {
            if (session.Status != SessionStatus.InGame
                || session.AttachedEntity is not { } body
                || !_mobState.IsAlive(body)
                || !_mind.TryGetMind(session, out var mind, out _)
                || !_jobs.MindTryGetJobId(mind, out var job)
                || job is not { } jobId)
                continue;

            living.Add(session);
            jobs.Add(jobId);
        }

        return living;
    }

    private int CountGhosts()
    {
        return _players.Sessions.Count(s => s.Status == SessionStatus.InGame && HasComp<GhostComponent>(s.AttachedEntity));
    }

    private int CountLivingAntags()
    {
        return _players.Sessions.Count(s => s.Status == SessionStatus.InGame
                                            && s.AttachedEntity is { } body
                                            && _mobState.IsAlive(body)
                                            && _mind.TryGetMind(s, out var mind, out _)
                                            && _roles.MindIsAntagonist(mind));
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
        var roles = _proto.Index(department).Roles;
        return jobs.Count(job => roles.Contains(job));
    }

    private TimeSpan RollMinutes(MinMax minutes)
    {
        return TimeSpan.FromMinutes(minutes.Next(RobustRandom));
    }
}
