// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Goobstation.Shared.SetSelector;
using Content.Pirate.Shared.Spy;
using Content.Server.Body.Systems;
using Content.Shared.Body.Components;
using Content.Shared.Body.Part;
using Content.Shared.Humanoid;
using Content.Shared.Mobs.Systems;
using Content.Shared.Objectives.Components;
using Content.Shared._Shitmed.Body.Organ;
using Robust.Shared.Containers;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.Pirate.Server.Spy;

public sealed partial class SpyRuleSystem
{
    [Dependency] private readonly ISharedPlayerManager _players = default!;
    [Dependency] private readonly BodySystem _body = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;

    // Pirate maps have no Trauma area prototypes. Snapshot the actual station items
    // once per refresh so newly built copies can't satisfy a location-specific order.
    private Dictionary<string, HashSet<EntityUid>> IndexTargets(IEnumerable<ProtoId<SpyBountyPrototype>> ids)
    {
        var index = new Dictionary<string, HashSet<EntityUid>>();
        var byPrototype = new Dictionary<string, string>();
        var byGroup = new Dictionary<string, string>();
        foreach (var id in ids)
        {
            switch (ProtoMan.Index(id).Selector)
            {
                case SpySpecificEntityBountySelectorEvent specific:
                    foreach (var proto in specific.Protos)
                        byPrototype[proto.Id] = id.Id;
                    break;
                case SpyStealTargetBountySelectorEvent group:
                    byGroup[group.StealTarget.Id] = id.Id;
                    break;
            }
        }

        var groups = GetEntityQuery<StealTargetComponent>();
        var query = EntityQueryEnumerator<MetaDataComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var meta, out var transform))
        {
            if (meta.EntityPrototype is not { } proto)
                continue;

            if (!byPrototype.TryGetValue(proto.ID, out var key) &&
                (!groups.TryComp(uid, out var group) || !byGroup.TryGetValue(group.StealGroup.Id, out key)))
                continue;

            if (_station.GetOwningStation(uid, transform) == null || _contractTargets.IsOccupied(uid))
                continue;

            if (!index.TryGetValue(key, out var entities))
                index.Add(key, entities = []);
            entities.Add(uid);
        }

        return index;
    }

    private void OnSetSelectorIssued(ref SetSelectorIssuedEvent args)
    {
        var query = EntityQueryEnumerator<SpyRuleComponent>();
        while (query.MoveNext(out var rule))
        {
            foreach (var (id, bounty) in rule.CurrentBounties)
            {
                if (bounty.Claimed || !rule.Targets.TryGetValue(id, out var targets) || !targets.Contains(args.Selector) ||
                    ProtoMan.Index(id).Selector is not SpyStealTargetBountySelectorEvent group)
                    continue;

                targets.Remove(args.Selector);
                foreach (var item in args.Items)
                    TrackIssuedTarget(item, group, targets);
            }
        }
    }

    private void TrackIssuedTarget(EntityUid item, SpyStealTargetBountySelectorEvent group, HashSet<EntityUid> targets)
    {
        if (TryComp<StealTargetComponent>(item, out var target) && target.StealGroup == group.StealTarget &&
            !_contractTargets.IsOccupied(item))
            targets.Add(item);

        if (!TryComp<ContainerManagerComponent>(item, out var manager))
            return;

        // Some kits issue a filled container, e.g. the sheath holding Justice.
        foreach (var container in _containers.GetAllContainers(item, manager))
        {
            foreach (var contained in container.ContainedEntities)
                TrackIssuedTarget(contained, group, targets);
        }
    }

    private bool TryCreateBounty(SpyBountyPrototype proto,
        Dictionary<string, HashSet<EntityUid>> targets,
        [NotNullWhen(true)] out SpyBounty? bounty,
        out HashSet<EntityUid>? valid)
    {
        bounty = null;
        valid = null;
        string item;
        SpriteSpecifier sprite;
        var descriptionKey = "spy-bounty-specific-desc";

        switch (proto.Selector)
        {
            case SpyPrototypeBountySelectorEvent any:
                item = ProtoMan.Index(any.Protos[0]).Name;
                sprite = new SpriteSpecifier.EntityPrototype(any.Protos[0]);
                descriptionKey = any.Description?.Id ?? "spy-bounty-default-desc";
                break;
            case SpySpecificEntityBountySelectorEvent specific:
                if (!targets.TryGetValue(proto.ID, out valid))
                    return false;
                item = ProtoMan.Index(specific.Protos[0]).Name;
                sprite = new SpriteSpecifier.EntityPrototype(specific.Protos[0]);
                break;
            case SpyStealTargetBountySelectorEvent group:
                if (!targets.TryGetValue(proto.ID, out valid))
                    return false;
                var target = ProtoMan.Index(group.StealTarget);
                item = Loc.GetString(target.Name);
                sprite = target.Sprite;
                break;
            case SpyOrganBountySelectorEvent organ:
                return TryCreateOrganBounty(proto.ID, organ, out bounty, out valid);
            default:
                return false;
        }

        bounty = new SpyBounty(proto.ID,
            Loc.GetString("spy-bounty-default-name", ("item", item)),
            Loc.GetString(descriptionKey, ("item", item)),
            sprite,
            string.Empty);
        return true;
    }

    private bool TryCreateOrganBounty(string id,
        SpyOrganBountySelectorEvent selector,
        [NotNullWhen(true)] out SpyBounty? bounty,
        out HashSet<EntityUid>? valid)
    {
        bounty = null;
        valid = null;
        var category = RobustRandom.Pick(selector.ValidOrgans);
        var candidates = new List<(EntityUid Crew, EntityUid Target, string Job)>();
        foreach (var session in _players.Sessions)
        {
            if (session.AttachedEntity is not { } player || !HasComp<HumanoidAppearanceComponent>(player) ||
                _mobState.IsDead(player) || !_mind.TryGetMind(player, out var mind, out _) ||
                _role.MindHasRole<SpyRoleComponent>(mind) || !_job.MindTryGetJob(mind, out var job) || job == null ||
                !_job.TryGetAllDepartments(job.ID, out var departments) ||
                departments.Any(d => selector.DepartmentBlacklist?.Contains(d.ID) == true) ||
                selector.DepartmentWhitelist is { } whitelist && !departments.Any(d => whitelist.Contains(d.ID)) ||
                FindOrgan(player, category) is not { } organ)
                continue;

            candidates.Add((player, organ, job.LocalizedName));
        }

        if (candidates.Count == 0)
            return false;

        var (crew, target, jobName) = RobustRandom.Pick(candidates);
        if (Prototype(target) is not { } proto)
            return false;

        valid = [target];
        bounty = new SpyBounty(id,
            Loc.GetString("spy-bounty-organ-name", ("uid", crew), ("organ", target)),
            Loc.GetString("spy-bounty-organ-desc", ("uid", crew), ("job", jobName), ("organ", target)),
            new SpriteSpecifier.EntityPrototype(proto.ID),
            string.Empty);
        return true;
    }

    private EntityUid? FindOrgan(EntityUid player, string category)
    {
        // Pirate represents limbs as body parts and the remaining targets as organ slots.
        foreach (var (id, part) in _body.GetBodyChildren(player))
        {
            if (part.PartType is BodyPartType.Arm or BodyPartType.Leg && $"{part.PartType}{part.Symmetry}" == category)
                return id;
        }

        foreach (var (id, organ) in _body.GetBodyOrgans(player))
        {
            if (string.Equals(organ.SlotId, category, StringComparison.OrdinalIgnoreCase) &&
                !HasComp<BrainComponent>(id) && !HasComp<HeartComponent>(id))
                return id;
        }

        return null;
    }
}
