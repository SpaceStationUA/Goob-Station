// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate: Starlight #4938.

using Content.Server.Administration.Managers;
using Content.Shared._Pirate.Administration.Ghost;
using Content.Shared.Actions;
using Content.Shared.Administration;
using Content.Shared.Eye;
using Content.Shared.Popups;
using Robust.Server.GameObjects;
using Robust.Shared.Player;

namespace Content.Server._Pirate.Administration.Ghost;

public sealed class AdminGhostVisibilitySystem : EntitySystem
{
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly IAdminManager _admins = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly VisibilitySystem _visibility = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<AdminGhostComponent, MapInitEvent>(OnInit);
        SubscribeLocalEvent<AdminGhostComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<AdminGhostComponent, ToggleAGhostHideEvent>(OnToggle);
    }

    private void OnInit(Entity<AdminGhostComponent> ent, ref MapInitEvent args)
    {
        _actions.AddAction(ent.Owner, ref ent.Comp.HideActionEntity, ent.Comp.HideAction);
    }

    private void OnShutdown(Entity<AdminGhostComponent> ent, ref ComponentShutdown args)
    {
        _actions.RemoveAction(ent.Owner, ent.Comp.HideActionEntity);
        if (ent.Comp.Hidden && !TerminatingOrDeleted(ent.Owner))
            _visibility.RemoveLayer(ent.Owner, (ushort) VisibilityFlags.Admin);
    }

    private void OnToggle(Entity<AdminGhostComponent> ent, ref ToggleAGhostHideEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner ||
            !TryComp<ActorComponent>(ent, out var actor) ||
            !_admins.HasAdminFlag(actor.PlayerSession, AdminFlags.Admin))
            return;

        args.Handled = true;
        ent.Comp.Hidden = !ent.Comp.Hidden;

        // PVS requires every bit of the entity's mask. Keep the ordinary ghost/round-end layers intact.
        if (ent.Comp.Hidden)
            _visibility.AddLayer(ent.Owner, (ushort) VisibilityFlags.Admin);
        else
            _visibility.RemoveLayer(ent.Owner, (ushort) VisibilityFlags.Admin);

        _actions.SetToggled(ent.Comp.HideActionEntity, ent.Comp.Hidden);
        var message = ent.Comp.Hidden ? "pirate-aghost-hidden" : "pirate-aghost-visible";
        _popup.PopupEntity(Loc.GetString(message), ent.Owner, ent.Owner);
    }
}
