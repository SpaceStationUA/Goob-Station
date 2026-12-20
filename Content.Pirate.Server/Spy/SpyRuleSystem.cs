// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Goobstation.Server.ManifestListings;
using Content.Goobstation.Shared.ManifestListings;
using Content.Goobstation.Shared.SetSelector;
using Content.Pirate.Shared.Spy;
using Content.Server.Antag;
using Content.Server.GameTicking.Rules;
using Content.Server.Mind;
using Content.Server.Roles;
using Content.Server.Roles.Jobs;
using Content.Server.Station.Systems;
using Content.Server.Store.Systems;
using Content.Server.Traitor.Uplink;
using Content.Shared.GameTicking.Components;
using Content.Shared.Mind;
using Content.Shared.NPC.Systems;
using Content.Shared.NPC.Prototypes;
using Content.Shared.Random;
using Content.Shared.Random.Helpers;
using Content.Shared.Roles;
using Content.Shared.Store;
using Content.Shared.Store.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Pirate.Server.Spy;

/// <summary>
/// Trauma Station's spy contracts, resolved on the server so two simultaneous
/// scans can never both grant the same bounty.
/// </summary>
public sealed partial class SpyRuleSystem : GameRuleSystem<SpyRuleComponent>
{
    [Dependency] private readonly AntagSelectionSystem _antag = default!;
    [Dependency] private readonly MindSystem _mind = default!;
    [Dependency] private readonly UplinkSystem _uplink = default!;
    [Dependency] private readonly SharedRoleSystem _role = default!;
    [Dependency] private readonly StationSystem _station = default!;
    [Dependency] private readonly StoreSystem _store = default!;
    [Dependency] private readonly JobSystem _job = default!;
    [Dependency] private readonly NpcFactionSystem _factions = default!;

    private static readonly ProtoId<NpcFactionPrototype> Syndicate = "Syndicate";

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SpyRuleComponent, AfterAntagEntitySelectedEvent>(AfterEntitySelected);
        SubscribeLocalEvent<SpyRoleComponent, GetBriefingEvent>(OnGetBriefing);
        SubscribeLocalEvent<SetSelectorIssuedEvent>(OnSetSelectorIssued);
        SubscribeLocalEvent<MindComponent, PrependObjectivesSummaryTextEvent>(OnPrepend, before: [typeof(ManifestListingsSystem)]);
        InitializeUplink();
    }

    private void AfterEntitySelected(Entity<SpyRuleComponent> ent, ref AfterAntagEntitySelectedEvent args)
    {
        var spy = args.EntityUid;
        if (!_mind.TryGetMind(spy, out var mindId, out _) ||
            !_role.MindHasRole<SpyRoleComponent>(mindId, out var role))
            return;

        var component = role.Value.Comp2;
        component.Rule = ent.Owner;
        _factions.AddFaction(spy, Syndicate);

        if (_uplink.FindUplinkTarget(spy) is { } pda)
            InstallUplink(pda, mindId, component);

        var hint = UpdateBriefing(component);
        _antag.SendBriefing(spy, Loc.GetString("spy-role-greeting") + "\n" + hint, null, ent.Comp.GreetSoundNotification);
    }

    private string UpdateBriefing(SpyRoleComponent role)
    {
        var hint = role.RingtoneCode is { } code
            ? Loc.GetString("spy-role-uplink-pda-short", ("code", string.Join("-", code).Replace("sharp", "#")))
            : Loc.GetString("spy-role-no-uplink-short");
        role.Briefing = Loc.GetString("spy-role-briefing-short") + "\n" + hint;
        return hint;
    }

    private void OnGetBriefing(Entity<SpyRoleComponent> ent, ref GetBriefingEvent args)
    {
        args.Append(ent.Comp.Briefing);
    }

    private void OnPrepend(Entity<MindComponent> mind, ref PrependObjectivesSummaryTextEvent args)
    {
        if (_role.MindHasRole<SpyRoleComponent>(mind.Owner, out var role))
            args.Text += Loc.GetString("spy-role-claimed-bounties", ("amount", role.Value.Comp2.ClaimedBounties)) + "\n";
    }

    protected override void ActiveTick(EntityUid uid, SpyRuleComponent component, GameRuleComponent gameRule, float frameTime)
    {
        if (Timing.CurTime < component.NextRefresh)
            return;

        if (component.Generation == 0)
            GenerateLootPool(uid, component);

        RefreshBounties(uid, component);
    }

    private void GenerateLootPool(EntityUid uid, SpyRuleComponent rule)
    {
        foreach (var difficulty in Enum.GetValues<SpyBountyDifficulty>())
            rule.LootPool[difficulty] = new();

        if (TryComp<StoreComponent>(uid, out var store))
        {
            var available = _store.GetAvailableListings(uid, uid, store);
            var additional = rule.AdditionalListings.Select(id => ProtoMan.Index(id));
            foreach (var listing in available.Concat<ListingData>(additional))
            {
                if (listing.ProductEntity == null ||
                    !listing.OriginalCost.TryGetValue(UplinkSystem.TelecrystalCurrencyPrototype, out var cost) ||
                    cost > rule.MaxCost)
                    continue;

                var difficulty = SpyBountyDifficulty.Easy;
                foreach (var (minimum, tier) in rule.CostToDifficulty)
                {
                    if (cost < minimum)
                        break;

                    difficulty = tier;
                }

                rule.LootPool[difficulty][listing.ID] = 1f;
            }
        }

        foreach (var reward in ProtoMan.EnumeratePrototypes<SpyRewardPrototype>())
            rule.LootPool[reward.Difficulty][reward.ID] = reward.Weight;
    }

    private void RefreshBounties(EntityUid uid, SpyRuleComponent rule)
    {
        rule.BeginRefresh(Timing.CurTime);
        if (rule.BountyPool.Count < rule.NumBounties)
        {
            FillBountyPool(rule);
            if (rule.BountyPool.Count < rule.NumBounties)
            {
                rule.ClaimedBounties.Clear();
                FillBountyPool(rule);
            }
        }

        var available = rule.LootPool.ToDictionary(pair => pair.Key, pair => new Dictionary<string, float>(pair.Value));
        var candidates = new Dictionary<ProtoId<SpyBountyPrototype>, float>(rule.BountyPool);
        var targets = IndexTargets(candidates.Keys);
        while (rule.CurrentBounties.Count < rule.NumBounties && candidates.Count > 0)
        {
            var id = RobustRandom.PickAndTake(candidates);
            var proto = ProtoMan.Index(id);
            if (!proto.Repeatable)
                rule.BountyPool.Remove(id);

            var rewards = available[proto.Difficulty];
            if (rewards.Count == 0 || !TryCreateBounty(proto, targets, out var bounty, out var valid))
                continue;

            var reward = RobustRandom.PickAndTake(rewards);
            rule.CurrentBounties.Add(id, bounty with { Reward = reward });
            if (valid != null)
                rule.Targets.Add(id, valid);
        }

        RefreshUplinks(uid);
    }

    private void FillBountyPool(SpyRuleComponent rule)
    {
        rule.BountyPool.Clear();
        foreach (var (poolId, weight) in ProtoMan.Index(rule.BountyPoolProto).Weights)
        {
            var pool = ProtoMan.Index<WeightedRandomPrototype>(poolId);
            var total = pool.Weights.Values.Sum();
            foreach (var (id, relativeWeight) in pool.Weights)
            {
                if (rule.ClaimedBounties.Contains(id) && !ProtoMan.Index<SpyBountyPrototype>(id).Repeatable)
                    continue;

                rule.BountyPool[id] = weight * relativeWeight / total;
            }
        }
    }

    private bool CanClaim(SpyBountyPrototype bounty, EntityUid mind)
    {
        if (!_job.MindTryGetJobId(mind, out var job) || job == null)
            return true;

        if (bounty.JobBlacklist?.Contains(job.Value) == true)
            return false;

        return bounty.DepartmentBlacklist is not { } blacklist ||
               !_job.TryGetAllDepartments(job.Value, out var departments) ||
               departments.All(x => !blacklist.Contains(x.ID));
    }
}
