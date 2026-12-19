// SPDX-License-Identifier: MIT
// Adapted from Starlight #7042 for Pirate's photo cards.

using Content.Server._Pirate.MassMedia;
using Content.Server._Pirate.Photo;
using Content.Server.CartridgeLoader.Cartridges;
using Content.Server.MassMedia.Components;
using Content.Shared._Pirate.CCVars;
using Content.Shared._Pirate.MassMedia;
using Content.Shared.CartridgeLoader;
using Content.Shared.CartridgeLoader.Cartridges;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.MassMedia.Components;
using Content.Shared.PDA;
using Content.Shared.Players.RateLimiting;
using Robust.Shared.Containers;
using Robust.Shared.Player;

namespace Content.Server.MassMedia.Systems;

public sealed partial class NewsSystem
{
    private const string PhotoSlotId = "photo";
    private const string PhotoRateLimitKey = "NewsPhotoView";

    [Dependency] private ItemSlotsSystem _itemSlots = default!;
    [Dependency] private PhotoSystem _photos = default!;
    [Dependency] private SharedPlayerRateLimitManager _rateLimit = default!;

    private void InitializeNewsPhoto()
    {
        _rateLimit.Register(PhotoRateLimitKey, new RateLimitRegistration(
            PirateVars.NewsPhotoViewRateLimitPeriod, PirateVars.NewsPhotoViewRateLimitCount, null));
        SubscribeLocalEvent<NewsWriterComponent, EntInsertedIntoContainerMessage>(OnPhotoInserted);
        SubscribeLocalEvent<NewsWriterComponent, EntRemovedFromContainerMessage>(OnPhotoRemoved);
    }

    private void OnPhotoInserted(Entity<NewsWriterComponent> ent, ref EntInsertedIntoContainerMessage args)
    {
        if (args.Container.ID == PhotoSlotId)
            UpdateWriterUi(ent);
    }

    private void OnPhotoRemoved(Entity<NewsWriterComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID == PhotoSlotId && !TerminatingOrDeleted(ent.Owner))
            UpdateWriterUi(ent);
    }

    private NetEntity? AttachedPhoto(EntityUid writer)
        => GetNetEntity(_itemSlots.GetItemOrNull(writer, PhotoSlotId));

    private bool TryPreparePhoto(Entity<NewsWriterComponent> ent, NewsWriterPublishMessage message, out byte[]? image)
    {
        image = null;
        if (message.Photo != AttachedPhoto(ent.Owner))
            return false;

        if (message.Photo is not { } photo)
            return true;

        // Reuse Pirate's PNG size/dimension limits and make a detached copy.
        if (!TryComp<PhotoCardComponent>(GetEntity(photo), out var card)
            || card.IsArchivedAlbumPhoto || card.CaptureRound != _ticker.RoundId
            || card.ImageData == null
            || !_photos.TryPreparePhotoCardData(card.ImageData, card.PreviewData, out var data, out _))
            return false;

        image = data;
        return true;
    }

    private void EjectPhoto(EntityUid writer, EntityUid actor)
    {
        if (_itemSlots.TryGetSlot(writer, PhotoSlotId, out var slot))
            _itemSlots.TryEjectToHands(writer, slot, actor);
    }

    private StationNewsMediaComponent? Media(EntityUid uid)
    {
        return _station.GetOwningStation(uid) is { } station
            ? CompOrNull<StationNewsMediaComponent>(station)
            : null;
    }

    private void OnMediaRequest(Entity<NewsReaderCartridgeComponent> ent, NewsReaderUiMessageEvent message)
    {
        var loader = GetEntity(message.LoaderUid);
        if (!_ui.IsUiOpen(loader, PdaUiKey.Key, message.Actor)
            || !TryComp<CartridgeLoaderComponent>(loader, out var pda)
            || pda.ActiveProgram != ent.Owner
            || !TryGetArticles(ent.Owner, out var articles)
            || (uint) ent.Comp.ArticleNumber >= (uint) articles.Count)
            return;

        var article = articles[ent.Comp.ArticleNumber];
        if (message.ArticleId != article.Id || Media(ent.Owner)?.Entries.GetValueOrDefault(article.Id) is not { } media)
            return;

        if (message.Action == NewsReaderUiAction.ViewPhoto)
        {
            if (media.Photo is not { } image || !TryComp<ActorComponent>(message.Actor, out var actor)
                || _rateLimit.CountAction(actor.PlayerSession, PhotoRateLimitKey) != RateLimitStatus.Allowed)
                return;

            RaiseNetworkEvent(new NewsArticlePhotoDataEvent(image, article.Title), actor.PlayerSession);
            return;
        }

        if (media.TryReact(loader, message.Action == NewsReaderUiAction.Like))
            UpdateReaderUi(ent, loader);
    }
}
