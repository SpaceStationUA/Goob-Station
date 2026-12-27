// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate: adapted from RMC14's RMCAdminGhostDragPossessionSystem.

using Content.Shared.Administration;
using Content.Shared.Administration.Managers;
using Content.Shared.DragDrop;
using Content.Shared.Ghost;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Player;

namespace Content.Shared._Pirate.Administration.Ghost;

public sealed class AdminGhostDragSystem : EntitySystem
{
    [Dependency] private readonly ISharedAdminManager _admins = default!;
    [Dependency] private readonly ISharedPlayerManager _players = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<GhostComponent, CanDragEvent>(OnCanDrag);
        SubscribeLocalEvent<GhostComponent, CanDropDraggedEvent>(OnCanDrop);
    }

    private void OnCanDrag(Entity<GhostComponent> ghost, ref CanDragEvent args)
    {
        // CanDragEvent has no user. Don't capture ordinary observers' mouse clicks.
        if (_players.LocalEntity is { } user && CanDrag(user, ghost.Owner))
            args.Handled = true;
    }

    private void OnCanDrop(Entity<GhostComponent> ghost, ref CanDropDraggedEvent args)
    {
        if (!CanDrag(args.User, ghost.Owner))
            return;

        args.Handled = true;
        args.CanDrop = IsBody(args.Target);
    }

    public bool CanDrag(EntityUid user, EntityUid ghost)
    {
        return TryComp<AdminGhostComponent>(user, out var admin) && !admin.BlockInteraction
            && _admins.HasAdminFlag(user, AdminFlags.Admin | AdminFlags.Fun)
            && HasComp<GhostComponent>(ghost) && !HasComp<AdminGhostComponent>(ghost);
    }

    public bool IsBody(EntityUid target)
    {
        return _mobs.IsAlive(target) && !HasComp<GhostComponent>(target) && !HasComp<ActorComponent>(target);
    }
}
