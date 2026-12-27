// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate: adapted from RMC14's RMCAdminGhostDragPossessionSystem.

using Content.Server.Administration;
using Content.Shared._Pirate.Administration.Ghost;
using Content.Shared.ActionBlocker;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.DragDrop;
using Content.Shared.Ghost;
using Content.Shared.Interaction;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Popups;
using Robust.Shared.Player;

namespace Content.Server._Pirate.Administration.Ghost;

public sealed class AdminGhostPossessionSystem : EntitySystem
{
    [Dependency] private readonly AdminGhostDragSystem _drag = default!;
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedMindSystem _minds = default!;
    [Dependency] private readonly QuickDialogSystem _dialogs = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly ISharedAdminLogManager _log = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<GhostComponent, DragDropDraggedEvent>(OnDrop);
    }

    private void OnDrop(Entity<GhostComponent> ghost, ref DragDropDraggedEvent args)
    {
        var admin = args.User;
        var target = args.Target;
        if (args.Handled || !_drag.CanDrag(admin, ghost.Owner))
            return;

        args.Handled = true;
        if (!TryGetTransfer(admin, ghost.Owner, target, out var transfer))
        {
            _popup.PopupEntity(Loc.GetString("pirate-aghost-transfer-unavailable"), admin, admin);
            return;
        }

        var source = ghost.Owner;
        var prompt = Loc.GetString("pirate-aghost-transfer-prompt",
            ("player", transfer.Player.Name),
            ("ghost", Name(source)),
            ("ghostId", GetNetEntity(source).ToString()),
            ("body", Name(target)),
            ("bodyId", GetNetEntity(target).ToString()));

        _dialogs.OpenConfirmation(transfer.Admin, Loc.GetString("pirate-aghost-transfer-title"), prompt,
            () => Confirm(admin, source, target, transfer));
    }

    private readonly record struct Transfer(ICommonSession Admin, ICommonSession Player, EntityUid Mind);

    private bool TryGetTransfer(EntityUid admin, EntityUid ghost, EntityUid target, out Transfer transfer)
    {
        transfer = default;
        if (TerminatingOrDeleted(admin) || TerminatingOrDeleted(ghost) || TerminatingOrDeleted(target)
            || !_drag.CanDrag(admin, ghost) || !_drag.IsBody(target)
            || !TryComp<ActorComponent>(admin, out var actor) || actor.PlayerSession.AttachedEntity != admin
            || !TryComp<ActorComponent>(ghost, out var observer) || observer.PlayerSession.AttachedEntity != ghost
            || !_minds.TryGetMind(observer.PlayerSession, out var mindId, out var mind) || mind.CurrentEntity != ghost
            || HasComp<VisitingMindComponent>(target)
            || Transform(admin).MapID != Transform(ghost).MapID || Transform(admin).MapID != Transform(target).MapID
            || !_blocker.CanInteract(admin, target)
            || !_interaction.InRangeUnobstructed(admin, ghost) || !_interaction.InRangeUnobstructed(admin, target))
            return false;

        // Disconnected players still own their bodies. Only the visiting owner's own mind may return.
        if (TryComp<MindContainerComponent>(target, out var container) && container.HasMind
            && (container.Mind != mindId || mind.OwnedEntity != target))
            return false;

        transfer = new Transfer(actor.PlayerSession, observer.PlayerSession, mindId);
        return true;
    }

    private void Confirm(EntityUid admin, EntityUid ghost, EntityUid target, Transfer expected)
    {
        if (!TryGetTransfer(admin, ghost, target, out var current) || current != expected)
        {
            if (expected.Admin.AttachedEntity == admin && !TerminatingOrDeleted(admin))
                _popup.PopupEntity(Loc.GetString("pirate-aghost-transfer-unavailable"), admin, admin);
            return;
        }

        // ControlMob also handles returning to the original body and can delete the ghost.
        var source = ToPrettyString(ghost);
        _minds.ControlMob(current.Player.UserId, target);
        if (current.Player.AttachedEntity == target && _minds.GetMind(target) == current.Mind)
            _log.Add(LogType.AdminCommands, LogImpact.High,
                $"{ToPrettyString(admin):player} transferred {source:player} into {ToPrettyString(target):entity}");
    }
}
