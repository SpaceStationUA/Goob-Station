// SPDX-License-Identifier: AGPL-3.0-only

using Content.Server._Pirate.Photo;
using Content.Shared._Pirate.Photo;
using Content.Shared.Storage;
using Content.Shared.UserInterface;
using Content.Shared.Verbs;
using Robust.Shared.Network;
using Robust.Shared.Utility;

namespace Content.Server._Pirate.RoundEnd.PhotoAlbum;

public sealed partial class PhotoAlbumSystem
{
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;
    [Dependency] private readonly PhotoSystem _photos = default!;

    internal void BindPersonalAlbum(EntityUid album, NetUserId owner)
    {
        if (!TryComp<PersistentPhotoAlbumComponent>(album, out var persistent) ||
            !persistent.SupportsPrivacy || persistent.OwnerUserId != null)
            return;

        persistent.OwnerUserId = owner;
        EnsureComp<PhotoAlbumProtectionComponent>(album);
        SetLocked(album, true);
    }

    public bool IsOwner(EntityUid album, EntityUid user)
    {
        return TryComp<PersistentPhotoAlbumComponent>(album, out var persistent) &&
               persistent.SupportsPrivacy && persistent.OwnerUserId is { } owner &&
               _player.TryGetSessionByEntity(user, out var session) && session.UserId == owner;
    }

    private void AddLockVerb(EntityUid album, EntityUid user, GetVerbsEvent<Verb> args)
    {
        if (!IsOwner(album, user))
            return;

        var locked = HasComp<PhotoAlbumLockComponent>(album);
        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString(locked ? "photoalbum-unlock" : "photoalbum-lock"),
            Icon = locked
                ? new SpriteSpecifier.Texture(new("/Textures/Interface/VerbIcons/unlock.svg.192dpi.png"))
                : new SpriteSpecifier.Texture(new("/Textures/Interface/VerbIcons/lock.svg.192dpi.png")),
            Act = () =>
            {
                if (!IsOwner(album, user) || locked != HasComp<PhotoAlbumLockComponent>(album))
                    return;

                SetLocked(album, !locked);
                _popup.PopupEntity(Loc.GetString(locked ? "photoalbum-unlocked" : "photoalbum-locked"), album, user);
            },
        });
    }

    private void SetLocked(EntityUid album, bool locked)
    {
        if (locked)
        {
            EnsureComp<PhotoAlbumLockComponent>(album);
            _ui.CloseUi(album, StorageComponent.StorageUiKey.Key);
        }
        else
            RemComp<PhotoAlbumLockComponent>(album);

        if (!_container.TryGetContainer(album, StorageComponent.ContainerId, out var storage))
            return;

        foreach (var card in storage.ContainedEntities)
        {
            if (!TryComp<PhotoCardComponent>(card, out var photo))
                continue;

            if (locked)
                ClosePhoto(card);

            _photos.UpdatePhotoCardAppearance(card, photo);
        }
    }

    private void ClosePhoto(EntityUid card)
    {
        _ui.CloseUi(card, PhotoCardUiKey.Key);
        _ui.SetUiState(card, PhotoCardUiKey.Key, null);
    }

    private void OnCardOpenAttempt(Entity<PhotoCardComponent> card, ref ActivatableUIOpenAttemptEvent args)
    {
        if (HasComp<PhotoAlbumLockComponent>(Transform(card).ParentUid))
            args.Cancel();
    }

    private void OnCardMessageAttempt(Entity<PhotoCardComponent> card, ref BoundUserInterfaceMessageAttempt args)
    {
        if (HasComp<PhotoAlbumLockComponent>(Transform(card).ParentUid))
            args.Cancel();
    }
}
