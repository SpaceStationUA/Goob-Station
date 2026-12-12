// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Pirate.Shared.Spy;
using Content.Server.Administration.Managers;
using Content.Server.Antag;
using Content.Server.Antag.Components;
using Content.Server.GameTicking;
using Content.Shared.Administration;
using Content.Shared.Database;
using Content.Shared.Ghost;
using Content.Shared.Mind;
using Content.Shared.Roles;
using Content.Shared.Verbs;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Pirate.Server.Administration.Systems;

public sealed class PirateAdminSpyVerbSystem : EntitySystem
{
    [Dependency] private readonly IAdminManager _admin = default!;
    [Dependency] private readonly AntagSelectionSystem _antag = default!;
    [Dependency] private readonly SharedMindSystem _mind = default!;
    [Dependency] private readonly SharedRoleSystem _roles = default!;
    [Dependency] private readonly GameTicker _ticker = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<GetVerbsEvent<Verb>>(OnGetVerbs);
    }

    private void OnGetVerbs(GetVerbsEvent<Verb> args)
    {
        if (!TryComp<ActorComponent>(args.User, out var actor) ||
            !_admin.HasAdminFlag(actor.PlayerSession, AdminFlags.Fun))
            return;

        if (!TryComp<ActorComponent>(args.Target, out var target) ||
            HasComp<GhostComponent>(args.Target) ||
            !_mind.TryGetMind(args.Target, out var mind, out _) ||
            _roles.MindHasRole<SpyRoleComponent>(mind))
            return;

        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("admin-verb-text-make-spy"),
            Category = VerbCategory.Antag,
            Icon = new SpriteSpecifier.EntityPrototype("SpyFedora"),
            Act = () => MakeSpy(target.PlayerSession),
            Impact = LogImpact.High,
            Message = Loc.GetString("admin-verb-make-spy"),
        });
    }

    private void MakeSpy(ICommonSession session)
    {
        var rule = GetOrCreateSpyRule();
        _antag.MakeAntag(rule, session, rule.Comp.Definitions[0]);
    }

    private Entity<AntagSelectionComponent> GetOrCreateSpyRule()
    {
        var query = EntityQueryEnumerator<SpyRuleComponent, AntagSelectionComponent>();
        while (query.MoveNext(out var uid, out _, out var selection))
        {
            if (_ticker.IsGameRuleAdded(uid))
                return (uid, selection);
        }

        // Only a manually created board should skip random selection, including late joins.
        var rule = _ticker.AddGameRule("SpyRuleRoundstart");
        var antag = Comp<AntagSelectionComponent>(rule);
        antag.AssignmentComplete = true;
        antag.Definitions[0] = antag.Definitions[0] with { LateJoinAdditional = false };
        _ticker.StartGameRule(rule);
        return (rule, antag);
    }
}
