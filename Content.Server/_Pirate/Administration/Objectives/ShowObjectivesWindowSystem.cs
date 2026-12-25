// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate: OmuStation #1916.

using Content.Server.Administration.Managers;
using Content.Shared._Pirate.Administration.Objectives;
using Content.Shared.Administration;
using Content.Shared.Database;
using Content.Shared.Heretic;
using Content.Shared.Mind;
using Content.Shared.Objectives;
using Content.Shared.Objectives.Components;
using Content.Shared.Objectives.Systems;
using Content.Shared.Verbs;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Server._Pirate.Administration.Objectives;

public sealed class ShowObjectivesWindowSystem : EntitySystem
{
    [Dependency] private readonly IAdminManager _admins = default!;
    [Dependency] private readonly SharedMindSystem _minds = default!;
    [Dependency] private readonly SharedObjectivesSystem _objectives = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<GetVerbsEvent<Verb>>(OnGetVerbs);
    }

    private void OnGetVerbs(GetVerbsEvent<Verb> args)
    {
        if (!TryComp<ActorComponent>(args.User, out var actor) ||
            !_admins.HasAdminFlag(actor.PlayerSession, AdminFlags.Debug) ||
            !TryComp<ActorComponent>(args.Target, out var target) ||
            !HasObjectives(target.PlayerSession))
            return;

        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("admin-verb-view-objectives-name"),
            Message = Loc.GetString("admin-verb-view-objectives-description"),
            Category = VerbCategory.Admin,
            Icon = new SpriteSpecifier.Rsi(new ResPath("/Textures/Interface/Actions/actions_borg.rsi"), "state-laws"),
            Impact = LogImpact.Low,
            Act = () =>
            {
                if (target.PlayerSession.AttachedEntity == args.Target)
                    Show(actor.PlayerSession, target.PlayerSession);
            },
        });
    }

    public bool HasObjectives(ICommonSession target)
        => _minds.TryGetMind(target, out var uid, out var mind) &&
           (mind.Objectives.Count > 0 || HasComp<HereticComponent>(uid));

    public bool Show(ICommonSession admin, ICommonSession target)
    {
        if (!_admins.HasAdminFlag(admin, AdminFlags.Debug) ||
            !_minds.TryGetMind(target, out var mindId, out var mind) ||
            mind.CurrentEntity is not { } character ||
            !Exists(character))
            return false;

        var groups = new Dictionary<string, List<ObjectiveInfo>>();
        foreach (var uid in mind.Objectives)
        {
            if (TryComp<ObjectiveComponent>(uid, out var component) &&
                _objectives.GetInfo(uid, mindId, mind) is { } objective)
                groups.GetOrNew(component.LocIssuer).Add(objective);
        }

        var sacrifices = new List<AdminSacrificeTarget>();
        if (TryComp<HereticComponent>(mindId, out var heretic))
        {
            foreach (var victim in heretic.SacrificeTargets)
            {
                var name = TryGetEntity(victim.Entity, out var entity) && TryComp<MetaDataComponent>(entity, out var meta)
                    ? meta.EntityName
                    : victim.Profile.Name;
                sacrifices.Add(new AdminSacrificeTarget(victim.Entity, name, victim.Job));
            }
        }

        if (groups.Count == 0 && sacrifices.Count == 0)
            return false;

        RaiseNetworkEvent(new ViewObjectivesWindowMessage(
            GetNetEntity(character),
            Name(character),
            mind.RoleType,
            mind.Subtype,
            groups,
            sacrifices), admin);
        return true;
    }
}
