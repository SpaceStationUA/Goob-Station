// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Goobstation.Server.Traitor.PenSpin;
using Content.Pirate.Server.Spy;
using Content.Pirate.Shared.Spy;
using Content.Server.Antag.Components;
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

        DisableUplinks(mind);
        RemComp<ContractsComponent>(mind);
        RemComp<RoleCodewordComponent>(mind);

        if (!_roles.MindIsAntagonist(mind.Owner))
        {
            foreach (var objective in mind.Comp.Objectives.ToArray())
            {
                _mind.TryRemoveObjective(mind, objective);
            }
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

    private void DisableUplinks(EntityUid mind)
    {
        var uplinks = new List<EntityUid>();
        var query = AllEntityQuery<StoreContractsComponent>();
        while (query.MoveNext(out var uid, out var contracts))
        {
            if (contracts.Mind == mind)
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
