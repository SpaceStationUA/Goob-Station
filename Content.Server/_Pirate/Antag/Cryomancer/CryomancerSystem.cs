// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Actions.Events;
using Content.Shared.Mind;
using Content.Shared.Roles;
using Content.Shared.Roles.Components;
using Content.Shared.Weapons.Ranged.Systems;

namespace Content.Server._Pirate.Antag.Cryomancer;

/// <summary>The grimoire filters buyers. Check again on use in case a tome or action changes hands.</summary>
[RegisterComponent]
public sealed partial class CryomancerSpellComponent : Component;

public sealed class CryomancerSystem : EntitySystem
{
    [Dependency] private readonly SharedMindSystem _mind = default!;
    [Dependency] private readonly SharedRoleSystem _roles = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CryomancerSpellComponent, ActionAttemptEvent>(OnCast);
        SubscribeLocalEvent<CryomancerSpellComponent, AttemptShootEvent>(OnShoot);
    }

    private bool CanCast(EntityUid user) =>
        _mind.TryGetMind(user, out var mind, out _) &&
        _roles.MindHasRole<WizardRoleComponent>(mind, out var role) && role.Value.Comp1.AntagPrototype?.Id == "Wizard";

    private void OnCast(Entity<CryomancerSpellComponent> ent, ref ActionAttemptEvent args) =>
        args.Cancelled |= !CanCast(args.User);

    private void OnShoot(Entity<CryomancerSpellComponent> ent, ref AttemptShootEvent args)
    {
        if (args.Cancelled || CanCast(args.User))
            return;

        args.Cancelled = true;
        args.Message = Loc.GetString("cryomancer-forbidden");
    }
}
