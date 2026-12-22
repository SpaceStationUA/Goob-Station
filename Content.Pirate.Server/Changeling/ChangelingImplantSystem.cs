// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Server.Changeling.GameTicking.Rules;
using Content.Goobstation.Shared.Changeling.Components;
using Content.Shared.Implants;
using Content.Shared.Implants.Components;
using Content.Shared.Mind;
using Content.Shared.Nutrition.Components;
using Content.Shared.Roles;
using Content.Shared.Roles.Components;
using Content.Shared.Store.Components;
using Content.Shared.Whitelist;
using Robust.Shared.Prototypes;

namespace Content.Pirate.Server.Changeling;

public sealed class ChangelingImplantSystem : EntitySystem
{
    [Dependency] private readonly ChangelingRuleSystem _rules = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly SharedMindSystem _minds = default!;
    [Dependency] private readonly SharedRoleSystem _roles = default!;
    [Dependency] private readonly EntityWhitelistSystem _whitelist = default!;

    private static readonly EntProtoId Rule = "Changeling";

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ChangelingImplantComponent, ImplantImplantedEvent>(OnImplanted);
        SubscribeLocalEvent<ChangelingImplantComponent, ImplantRemovedEvent>(OnRemoved);
    }

    private void OnImplanted(Entity<ChangelingImplantComponent> ent, ref ImplantImplantedEvent args)
    {
        var target = args.Implanted;
        // Forced implants bypass the implanter's blacklist.
        if (!TryComp<SubdermalImplantComponent>(ent, out var implant)
            || !_whitelist.CheckBoth(target, implant.Blacklist, implant.Whitelist)
            || !_prototypes.Index(Rule).TryGetComponent<ChangelingRuleComponent>(out var rule, Factory))
            return;

        _rules.GrantAbilities(target, rule);
        ent.Comp.GrantedAbilities = true;
    }

    private void OnRemoved(Entity<ChangelingImplantComponent> ent, ref ImplantRemovedEvent args)
    {
        if (!ent.Comp.GrantedAbilities)
            return;

        ent.Comp.GrantedAbilities = false;
        var target = args.Implanted;
        // The player may have received the real role while the implant was installed.
        if (_minds.TryGetMind(target, out var mind, out _) && _roles.MindHasRole<ChangelingRoleComponent>(mind))
            return;

        RemComp<ChangelingComponent>(target);
        RemComp<ChangelingIdentityComponent>(target);
        RemComp<StoreComponent>(target);
        EnsureComp<HungerComponent>(target);
        EnsureComp<ThirstComponent>(target);
    }
}
