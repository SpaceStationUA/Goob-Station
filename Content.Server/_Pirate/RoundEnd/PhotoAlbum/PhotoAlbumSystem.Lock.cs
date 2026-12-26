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
            else
                RestorePhotoMetadata(card);

            _photos.UpdatePhotoCardAppearance(card, photo);
        }
    }

    private void ClosePhoto(EntityUid card)
    {
        _ui.CloseUi(card, PhotoCardUiKey.Key);
        _ui.SetUiState(card, PhotoCardUiKey.Key, null);

        // Metadata is replicated to nearby clients even for cards inside closed storage.
        var metadata = MetaData(card);
        var protection = EnsureComp<PhotoAlbumProtectionComponent>(card);
        protection.HiddenMetadata ??= (metadata.EntityName, metadata.EntityDescription);
        _metaData.SetEntityName(card, metadata.EntityPrototype?.Name ?? string.Empty, metadata, raiseEvents: false);
        _metaData.SetEntityDescription(card, string.Empty, metadata);
    }

    private void RestorePhotoMetadata(EntityUid card)
    {
        if (!TryComp<PhotoAlbumProtectionComponent>(card, out var protection) ||
            protection.HiddenMetadata is not { } text || TerminatingOrDeleted(card))
            return;

        protection.HiddenMetadata = null;
        _metaData.SetEntityName(card, text.Name, raiseEvents: false);
        _metaData.SetEntityDescription(card, text.Description);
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
