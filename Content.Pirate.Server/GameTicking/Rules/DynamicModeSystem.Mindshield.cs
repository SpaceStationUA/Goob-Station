// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Goobstation.Server.Traitor.PenSpin;
using Content.Pirate.Server.GameTicking.Rules.Components;
using Content.Pirate.Server.Spy;
using Content.Pirate.Shared.Spy;
using Content.Server.Antag;
using Content.Server.Antag.Components;
using Content.Server.GameTicking.Rules;
using Content.Server.Traitor.Uplink;
using Content.Shared._Pirate.Reputation;
using Content.Shared.IdentityManagement;
using Content.Shared.Implants.Components;
using Content.Shared.Mind;
using Content.Shared.Mindshield.Components;
using Content.Shared.NPC.Prototypes;
using Content.Shared.NPC.Systems;
using Content.Shared.PDA.Ringer;
using Content.Shared.Popups;
using Content.Shared.Roles.RoleCodeword;
using Content.Shared.Store;
using Content.Shared.Stunnable;
using Robust.Shared.Prototypes;

namespace Content.Pirate.Server.GameTicking.Rules;

public sealed partial class DynamicModeSystem
{
    [Dependency] private NpcFactionSystem _factions = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedStunSystem _stun = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;
    [Dependency] private SpyRuleSystem _spies = default!;

    private static readonly ProtoId<NpcFactionPrototype> Syndicate = "Syndicate";
    private static readonly ProtoId<NpcFactionPrototype> NanoTrasen = "NanoTrasen";
    private static readonly TimeSpan MindshieldStun = TimeSpan.FromSeconds(4);

    private void InitializeMindshield()
    {
        SubscribeLocalEvent<MindShieldComponent, ComponentInit>(OnMindshieldInit);
        SubscribeLocalEvent<DynamicRoleGrantsComponent, AntagSelectLocationEvent>(OnRoleGranting);
        SubscribeLocalEvent<DynamicRoleGrantsComponent, AfterAntagEntitySelectedEvent>(OnRoleGranted,
            after:
            [
                typeof(AntagObjectivesSystem),
                typeof(AntagRandomObjectivesSystem),
                typeof(SpyRuleSystem),
                typeof(TraitorRuleSystem),
            ]);
    }

    // The last event before the role and its objectives are added.
    private void OnRoleGranting(Entity<DynamicRoleGrantsComponent> ent, ref AntagSelectLocationEvent args)
    {
        ent.Comp.PreviousObjectives = _mind.TryGetMind(args.Entity, out _, out var mind)
            ? mind.Objectives.ToHashSet()
            : new HashSet<EntityUid>();
    }

    private void OnRoleGranted(Entity<DynamicRoleGrantsComponent> ent, ref AfterAntagEntitySelectedEvent args)
    {
        if (!_mind.TryGetMind(args.EntityUid, out var mindId, out var mind))
            return;

        ent.Comp.Objectives[mindId] = mind.Objectives.Where(o => !ent.Comp.PreviousObjectives.Contains(o)).ToList();

        var uplinks = new HashSet<EntityUid>();
        var query = AllEntityQuery<StoreContractsComponent>();
        while (query.MoveNext(out var uid, out var contracts))
        {
            if (contracts.Mind == mindId)
                uplinks.Add(uid);
        }

        ent.Comp.Uplinks[mindId] = uplinks;
    }

    // Startup and MapInit of this component already belong to the blood brother and revolutionary systems.
    private void OnMindshieldInit(Entity<MindShieldComponent> ent, ref ComponentInit args)
    {
        if (!_mind.TryGetMind(ent, out var mindId, out var mind))
            return;

        var query = QueryActiveRules();
        while (query.MoveNext(out _, out _, out var mode, out _))
        {
            foreach (var (rule, entry) in mode.Drafted)
            {
                if (entry.RemovedByMindshield && _antag.GetAntagMinds(rule).Any(m => m.Owner == mindId))
                    RemoveDraftedRole(ent, (mindId, mind), rule);
            }
        }
    }

    // The mind stays on the rule's list, so its place is not refunded and the mode does not buy a replacement.
    private void RemoveDraftedRole(EntityUid body, Entity<MindComponent> mind, EntityUid rule)
    {
        if (!TryComp<AntagSelectionComponent>(rule, out var selection))
            return;

        var hasRewards = _roles.MindHasRole<SpyRoleComponent>(mind.Owner, out var spy)
                         && _spies.ReleaseUplink(spy.Value.Comp2);

        var removed = false;
        foreach (var role in selection.Definitions.SelectMany(d => d.MindRoles ?? []))
        {
            removed |= _roles.MindRemoveRole(mind.AsNullable(), role.Id);
        }

        // The role is already gone when a second shield is implanted after the first one was removed.
        if (!removed)
            return;

        var objectives = new List<EntityUid>();
        var issuedUplinks = new HashSet<EntityUid>();
        if (TryComp<DynamicRoleGrantsComponent>(rule, out var grants))
        {
            if (grants.Objectives.Remove(mind, out var grantedObjectives))
                objectives.AddRange(grantedObjectives);
            if (grants.Uplinks.Remove(mind, out var grantedUplinks))
                issuedUplinks = grantedUplinks;
        }

        if (TryComp<ContractsComponent>(mind, out var contracts))
            objectives.AddRange(contracts.Objectives.OfType<EntityUid>());

        DisableUplinks(mind, issuedUplinks);
        RemComp<ContractsComponent>(mind);
        RemComp<RoleCodewordComponent>(mind);

        foreach (var objective in objectives)
        {
            _mind.TryRemoveObjective(mind, objective);
        }

        _factions.RemoveFaction(body, Syndicate, false);
        _factions.AddFaction(body, NanoTrasen);

        _stun.TryUpdateParalyzeDuration(body, MindshieldStun);
        _popup.PopupEntity(
            Loc.GetString("dynamic-mode-mindshield-popup", ("name", Identity.Entity(body, EntityManager))),
            body,
            PopupType.MediumCaution);

        var briefing = Loc.GetString("dynamic-mode-mindshield-briefing");
        if (hasRewards)
            briefing += "\n" + Loc.GetString("dynamic-mode-mindshield-spy-rewards");
        _antag.SendBriefing(body, briefing, Color.Red, null);
    }

    // An extracted implant loses its mind but keeps the telecrystals; one bound to another agent is theirs now.
    private void DisableUplinks(EntityUid mind, HashSet<EntityUid> issued)
    {
        var uplinks = new List<EntityUid>();
        var query = AllEntityQuery<StoreContractsComponent>();
        while (query.MoveNext(out var uid, out var contracts))
        {
            if (contracts.Mind == mind || contracts.Mind == null && issued.Contains(uid))
                uplinks.Add(uid);
        }

        foreach (var uplink in uplinks)
        {
            _ui.CloseUi(uplink, StoreUiKey.Key);
            _ui.CloseUi(uplink, ContractsUiKey.Key);
            RemComp<StoreContractsComponent>(uplink);

            if (HasComp<SubdermalImplantComponent>(uplink))
            {
                QueueDel(uplink);
                continue;
            }

            RemComp<UplinkComponent>(uplink);
            RemComp<RingerUplinkComponent>(uplink);
            RemComp<PenSpinUplinkComponent>(uplink);
        }
    }
}
