// SPDX-License-Identifier: AGPL-3.0-only

using System;
using System.Linq;
using Content.Server._Pirate.Photo;
using Content.Server._Pirate.RoundEnd.PhotoAlbum;
using Content.Shared._Pirate.Photo;
using Content.Shared.Storage;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class PersonalPhotoAlbumTest
{
    [Test]
    public async Task LockedAlbumRestoresCardsAndRejectsAccessUntilOwnerUnlocks()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var ui = server.System<SharedUserInterfaceSystem>();
            var containers = server.System<SharedContainerSystem>();
            var albums = server.System<PhotoAlbumSystem>();
            var verbs = server.System<SharedVerbSystem>();
            var owner = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var stranger = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var player = pair.Player!;
            server.PlayerMan.SetAttachedEntity(player, owner);
            var album = em.SpawnAttachedTo("PhotoAlbumLoadoutSigned", map.GridCoords);
            var storage = em.GetComponent<StorageComponent>(album).Container;
            var persistent = em.GetComponent<PersistentPhotoAlbumComponent>(album);
            persistent.IsPublic = false;
            albums.BindPersonalAlbum(album, player.UserId);
            var spare = em.SpawnAttachedTo("PhotoCard", map.GridCoords);
            var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
            server.System<PhotoAlbumPersistenceSystem>().RestoreAlbumSnapshot(album, em.GetComponent<PhotoAlbumComponent>(album),
                new PersistentPhotoAlbumSnapshot
                {
                    Photos = [new PersistentPhotoData
                    {
                        ImageData = png, PreviewData = png, BaseDescription = "Private subject", CustomName = "Private title",
                    }],
                });
            var card = storage.ContainedEntities.Single();
            var metadata = em.GetComponent<MetaDataComponent>(card);
            Assert.That(metadata.EntityDescription, Is.Empty);
            Assert.That(em.GetComponent<PhotoCardComponent>(card).IsArchivedAlbumPhoto, Is.True);
            Assert.That(em.HasComponent<PhotoAlbumLockComponent>(album), Is.True);
            Assert.That(containers.Insert(spare, storage), Is.False);
            Assert.That(containers.CanRemove(card, storage), Is.False);
            Assert.That(ui.TryOpenUi(album, StorageComponent.StorageUiKey.Key, stranger), Is.False);
            Assert.That(ui.TryOpenUi(card, PhotoCardUiKey.Key, stranger), Is.False);

            Verb? Find(EntityUid target, EntityUid user, string key) =>
                verbs.GetLocalVerbs(target, user, typeof(Verb)).SingleOrDefault(v => v.Text == Loc.GetString(key));

            Assert.That(Find(album, stranger, "photoalbum-unlock"), Is.Null);
            Find(album, owner, "photoalbum-unlock")!.Act!();
            Assert.That(metadata.EntityDescription, Does.Contain("Private subject"));
            var description = metadata.EntityDescription;
            server.System<MetaDataSystem>().SetEntityName(card, "Private copy");
            Assert.That(em.HasComponent<PhotoAlbumLockComponent>(album), Is.False);
            Assert.That(containers.CanRemove(card, storage), Is.True);
            Assert.That(ui.TryOpenUi(album, StorageComponent.StorageUiKey.Key, owner), Is.True);
            Assert.That(ui.TryOpenUi(card, PhotoCardUiKey.Key, owner), Is.True);
            Assert.That(Find(card, owner, "pirate-photo-album-print-copy"), Is.Not.Null);
            Find(album, owner, "photoalbum-lock")!.Act!();
            Assert.That(metadata.EntityName, Is.Not.EqualTo("Private copy"));
            Assert.That(metadata.EntityDescription, Is.Empty);
            Assert.That(ui.IsUiOpen(album, StorageComponent.StorageUiKey.Key), Is.False);
            Assert.That(ui.IsUiOpen(card, PhotoCardUiKey.Key), Is.False);
            Assert.That(containers.CanRemove(card, storage), Is.False);
            Assert.That(persistent.EffectiveIsPublic, Is.False);
            var photo = em.GetComponent<PhotoCardComponent>(card);
            Assert.That(server.System<PhotoSystem>().TryCreatePersistentPhotoData(photo, out var saved), Is.True);
            Assert.That(saved!.CustomName, Is.EqualTo("Private title"));
            Assert.That(saved!.BaseDescription, Is.EqualTo("Private subject"));
            Find(album, owner, "photoalbum-unlock")!.Act!();
            Assert.That(metadata.EntityName, Is.EqualTo("Private copy"));
            Assert.That(metadata.EntityDescription, Is.EqualTo(description));

            var ordinary = em.SpawnAttachedTo("PhotoAlbum", map.GridCoords);
            albums.BindPersonalAlbum(ordinary, player.UserId);
            Assert.That(containers.Insert(spare, em.GetComponent<StorageComponent>(ordinary).Container), Is.True);
        });
        await pair.CleanReturnAsync();
    }
}
