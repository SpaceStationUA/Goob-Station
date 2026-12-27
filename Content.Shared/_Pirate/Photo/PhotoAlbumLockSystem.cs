// SPDX-License-Identifier: AGPL-3.0-only

using Content.Shared.Storage;
using Robust.Shared.Containers;
using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.Photo;

/// <summary>Present only while the owner has the album locked.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class PhotoAlbumLockComponent : Component
{
    // Only the server restoring its own saved card can insert it into a closed album.
    public EntityUid? RestoringPhoto;
}

public sealed class PhotoAlbumLockSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PhotoAlbumLockComponent, StorageInteractAttemptEvent>(OnInteract);
        SubscribeLocalEvent<PhotoAlbumLockComponent, BoundUserInterfaceMessageAttempt>(OnUiAttempt);
        SubscribeLocalEvent<PhotoAlbumLockComponent, ContainerIsInsertingAttemptEvent>(OnInsert);
        SubscribeLocalEvent<PhotoAlbumLockComponent, ContainerIsRemovingAttemptEvent>(OnRemove);
    }

    private void OnInteract(Entity<PhotoAlbumLockComponent> ent, ref StorageInteractAttemptEvent args)
    {
        args.Cancelled = true;
    }

    private void OnUiAttempt(Entity<PhotoAlbumLockComponent> ent, ref BoundUserInterfaceMessageAttempt args)
    {
        if (args.UiKey is StorageComponent.StorageUiKey.Key)
            args.Cancel();
    }

    private void OnInsert(Entity<PhotoAlbumLockComponent> ent, ref ContainerIsInsertingAttemptEvent args)
    {
        if (args.Container.ID == StorageComponent.ContainerId && ent.Comp.RestoringPhoto != args.EntityUid)
            args.Cancel();
    }

    private void OnRemove(Entity<PhotoAlbumLockComponent> ent, ref ContainerIsRemovingAttemptEvent args)
    {
        if (args.Container.ID == StorageComponent.ContainerId)
            args.Cancel();
    }
}
