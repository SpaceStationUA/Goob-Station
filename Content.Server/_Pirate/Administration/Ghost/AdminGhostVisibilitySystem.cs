// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate: Starlight #4938.

using Content.Pirate.Shared.Components;
using Content.Server.Administration;
using Content.Server.Administration.Managers;
using Content.Shared._Pirate.Administration.Ghost;
using Content.Shared.Actions;
using Content.Shared.Administration;
using Content.Shared.Eye;
using Content.Shared.Follower;
using Content.Shared.Follower.Components;
using Content.Shared.Ghost;
using Content.Shared.Popups;
using Robust.Server.GameObjects;
using Robust.Shared.Player;

namespace Content.Server._Pirate.Administration.Ghost;

public sealed class AdminGhostVisibilitySystem : EntitySystem
{
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly IAdminManager _admins = default!;
    [Dependency] private readonly SharedEyeSystem _eyes = default!;
    [Dependency] private readonly FollowerSystem _followers = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly VisibilitySystem _visibility = default!;

    private const ushort AdminLayer = (ushort) VisibilityFlags.Admin;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<AdminGhostComponent, MapInitEvent>(OnInit);
        SubscribeLocalEvent<AdminGhostComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<AdminGhostComponent, ToggleAGhostHideEvent>(OnToggle);
        SubscribeLocalEvent<AdminGhostComponent, PlayerAttachedEvent>(OnAttached);
        SubscribeLocalEvent<AdminGhostComponent, GetVisMaskEvent>(OnGetVisMask);
        _admins.OnPermsChanged += OnPermsChanged;
    }

    public override void Shutdown()
    {
        _admins.OnPermsChanged -= OnPermsChanged;
        base.Shutdown();
    }

    private void OnInit(Entity<AdminGhostComponent> ent, ref MapInitEvent args)
    {
        _actions.AddAction(ent.Owner, ref ent.Comp.HideActionEntity, ent.Comp.HideAction);
    }

    private void OnShutdown(Entity<AdminGhostComponent> ent, ref ComponentShutdown args)
    {
        // The ghost and its actions are deleted together on unvisit. Only undo live component removal.
        if (TerminatingOrDeleted(ent.Owner))
            return;

        UpdateAccess(ent, false);
        _actions.RemoveAction(ent.Owner, ent.Comp.HideActionEntity);
    }

    private void OnGetVisMask(Entity<AdminGhostComponent> ent, ref GetVisMaskEvent args)
    {
        // Ghost startup and subfloor toggles rebuild the eye mask from scratch.
        if (ent.Comp.LifeStage <= ComponentLifeStage.Running && _admins.HasAdminFlag(ent.Owner, AdminFlags.Admin))
            args.VisibilityMask |= AdminLayer;
    }

    private void OnPermsChanged(AdminPermsChangedEventArgs args)
    {
        if (args.Player.AttachedEntity is { } uid &&
            TryComp<AdminGhostComponent>(uid, out var ghost))
            UpdateAccess((uid, ghost), _admins.HasAdminFlag(args.Player, AdminFlags.Admin));
    }

    private void OnAttached(Entity<AdminGhostComponent> ent, ref PlayerAttachedEvent args)
    {
        // Temporary possessions keep the original ghost alive while the player is detached.
        UpdateAccess(ent, _admins.HasAdminFlag(args.Player, AdminFlags.Admin));
    }

    private void UpdateAccess(Entity<AdminGhostComponent> ent, bool allowed)
    {
        // Held and equipped items inherit the ghost's visibility layer. The owner needs to see it too.
        if (TryComp<EyeComponent>(ent, out var eye))
            _eyes.SetVisibilityMask(ent, WithAdminLayer(eye.VisibilityMask, allowed), eye);

        if (TryComp<GhostTargetingComponent>(ent, out var spirit) &&
            spirit.SavedState is { VisibilityMask: { } mask } saved)
            saved.VisibilityMask = WithAdminLayer(mask, allowed);

        if (allowed)
            return;

        if (ent.Comp.Hidden)
            SetHidden(ent, false);

        if (TryComp<FollowerComponent>(ent, out var follower) && !_followers.CanGhostFollow(ent, follower.Following))
            _followers.StopFollowingEntity(ent, follower.Following);
    }

    private static int WithAdminLayer(int mask, bool enabled) =>
        enabled ? mask | AdminLayer : mask & ~AdminLayer;

    private void OnToggle(Entity<AdminGhostComponent> ent, ref ToggleAGhostHideEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner ||
            !TryComp<ActorComponent>(ent, out var actor) ||
            !_admins.HasAdminFlag(actor.PlayerSession, AdminFlags.Admin))
            return;

        args.Handled = true;
        SetHidden(ent, !ent.Comp.Hidden);
        var message = ent.Comp.Hidden ? "pirate-aghost-hidden" : "pirate-aghost-visible";
        _popup.PopupEntity(Loc.GetString(message), ent.Owner, ent.Owner);
    }

    private void SetHidden(Entity<AdminGhostComponent> ent, bool hidden)
    {
        ent.Comp.Hidden = hidden;
        _actions.SetToggled(ent.Comp.HideActionEntity, hidden);

        if (hidden)
        {
            // A ghost can also be following an item or another observer attached to the admin.
            var query = EntityQueryEnumerator<GhostComponent, FollowerComponent>();
            while (query.MoveNext(out var uid, out _, out var follower))
            {
                if (!_followers.CanGhostFollow(uid, follower.Following))
                    _followers.StopFollowingEntity(uid, follower.Following);
            }
        }

        // The targeted spirit uses its own layer. Update the observer mask restored on return.
        if (TryComp<GhostTargetingComponent>(ent, out var spirit) &&
            spirit.SavedState is { VisibilityLayers: { } layers } saved)
        {
            saved.VisibilityLayers = WithAdminLayer(layers, hidden);
            return;
        }

        // PVS requires every bit of the entity's mask. Keep the ordinary ghost/round-end layers intact.
        if (hidden)
            _visibility.AddLayer(ent.Owner, AdminLayer);
        else
            _visibility.RemoveLayer(ent.Owner, AdminLayer);
    }
}
