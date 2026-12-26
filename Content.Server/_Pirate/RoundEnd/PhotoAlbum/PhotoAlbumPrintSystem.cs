// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._DV.CartridgeLoader.Cartridges;
using Content.Server._Pirate.Photo;
using Content.Server.Fax;
using Content.Server.Popups;
using Content.Shared.ActionBlocker;
using Content.Shared.Fax.Components;
using Content.Shared.Interaction;
using Content.Shared.Storage;
using Content.Shared.Verbs;
using Robust.Shared.Containers;

namespace Content.Server._Pirate.RoundEnd.PhotoAlbum;

public sealed class PhotoAlbumPrintSystem : EntitySystem
{
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly PhotoAlbumSystem _albums = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly FaxSystem _fax = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly NanoChatCartridgeSystem _nanoChat = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PhotoAlbumProtectionComponent, GetVerbsEvent<Verb>>(OnGetVerbs);
    }

    private void OnGetVerbs(Entity<PhotoAlbumProtectionComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || !args.CanComplexInteract ||
            !TryComp<PhotoCardComponent>(ent.Owner, out var photo) || photo.ImageData is not { Length: > 0 } ||
            !InOpenPersonalAlbum(ent.Owner, user))
            return;

        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("pirate-photo-album-print-copy"),
            Act = () => PrintCopy(ent.Owner, user),
        });
    }

    private bool InOpenPersonalAlbum(EntityUid card, EntityUid user)
        => _containers.TryGetContainingContainer(card, out var container) &&
           container.ID == StorageComponent.ContainerId &&
           _albums.IsOwner(container.Owner, user) &&
           _ui.IsUiOpen(container.Owner, StorageComponent.StorageUiKey.Key, user);

    private void PrintCopy(EntityUid card, EntityUid user)
    {
        if (!TryComp<PhotoCardComponent>(card, out var photo) || !InOpenPersonalAlbum(card, user) ||
            !_blocker.CanComplexInteract(user) || !_blocker.CanInteract(user, card) ||
            !_interaction.InRangeAndAccessible(user, card))
            return;

        var origin = Transform(user).Coordinates;
        var nearest = float.PositiveInfinity;
        EntityUid? printer = null;
        foreach (var (uid, fax) in _lookup.GetEntitiesInRange<FaxMachineComponent>(
                     origin, SharedInteractionSystem.InteractionRange, LookupFlags.Uncontained))
        {
            if (!origin.TryDistance(EntityManager, Transform(uid).Coordinates, out var distance) ||
                distance >= nearest || !_fax.CanQueueNanoChatPhotoPrint(uid, fax) ||
                !_interaction.InRangeAndAccessible(user, uid) || !_blocker.CanInteract(user, uid))
                continue;

            printer = uid;
            nearest = distance;
        }

        if (printer is not { } target)
        {
            _popup.PopupEntity(Loc.GetString("pirate-photo-album-no-fax"), user, user);
            return;
        }

        var queued = _nanoChat.TryCreateStoredPhoto(photo, out var data) &&
                     _fax.TryQueueNanoChatPhotoPrint(target, user, data);
        _popup.PopupEntity(Loc.GetString(queued ? "nano-chat-photo-printed" : "nano-chat-photo-print-failed"), target, user);
    }
}
