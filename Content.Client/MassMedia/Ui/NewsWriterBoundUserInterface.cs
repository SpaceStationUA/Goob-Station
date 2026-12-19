// SPDX-License-Identifier: AGPL-3.0-or-later

using JetBrains.Annotations;
using Content.Shared.MassMedia.Systems;
using Content.Shared.Containers.ItemSlots; // Pirate
using Content.Shared.MassMedia.Components;
using Robust.Client.UserInterface;
using Robust.Shared.Utility;

namespace Content.Client.MassMedia.Ui;

[UsedImplicitly]
public sealed class NewsWriterBoundUserInterface : BoundUserInterface
{
    [ViewVariables]
    private NewsWriterMenu? _menu;
    // Pirate: identify the card and article as they were shown to this editor.
    private NetEntity? _photo;
    private NewsArticle[] _articles = [];
    private bool _waitingForDraft;

    public NewsWriterBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {

    }

    protected override void Open()
    {
        base.Open();

        _menu = this.CreateWindow<NewsWriterMenu>();

        _menu.ArticleEditorPanel.PublishButtonPressed += OnPublishButtonPressed;
        _menu.DeleteButtonPressed += OnDeleteButtonPressed;
        _menu.ArticleEditorPanel.EjectPhoto.OnPressed += _ => SendMessage(new ItemSlotButtonPressedEvent("photo", tryInsert: false)); // Pirate

        _menu.CreateButtonPressed += OnCreateButtonPressed;
        _menu.ArticleEditorPanel.ArticleDraftUpdated += OnArticleDraftUpdated;

        SendMessage(new NewsWriterArticlesRequestMessage());
    }

    // Pirate
    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);
        if (message is NewsWriterPublishedMessage)
            _menu?.ArticleEditorPanel.Published();
        else if (message is NewsWriterDraftMessage draft && _waitingForDraft)
        {
            _waitingForDraft = false;
            _menu?.ArticleEditorPanel.OpenDraft(draft.Title, draft.Content);
        }
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is not NewsWriterBoundUserInterfaceState cast)
            return;

        // Pirate
        if (_menu == null)
            return;

        _photo = cast.Photo;
        _articles = cast.Articles;
        _menu.ArticleEditorPanel.PhotoStatus.Text = Loc.GetString(_photo.HasValue ? "news-write-photo-attached" : "news-write-photo-empty");
        _menu.ArticleEditorPanel.EjectPhoto.Visible = _photo.HasValue;
        _menu.UpdateUI(cast.Articles, cast.PublishEnabled, cast.NextPublish);
    }

    private void OnPublishButtonPressed()
    {
        var title = _menu?.ArticleEditorPanel.TitleField.Text.Trim() ?? "";
        if (_menu == null || title.Length == 0)
            return;

        var stringContent = Rope.Collapse(_menu.ArticleEditorPanel.ContentField.TextRope).Trim();

        if (stringContent.Length == 0)
            return;

        var name = title.Length <= SharedNewsSystem.MaxTitleLength
            ? title
            : $"{title[..(SharedNewsSystem.MaxTitleLength - 3)]}...";

        var content = stringContent.Length <= SharedNewsSystem.MaxContentLength
            ? stringContent
            : $"{stringContent[..(SharedNewsSystem.MaxContentLength - 3)]}...";


        SendMessage(new NewsWriterPublishMessage(name, content, _photo));
    }

    private void OnDeleteButtonPressed(int articleNum)
    {
        if (_menu == null)
            return;

        if ((uint) articleNum < (uint) _articles.Length)
            SendMessage(new NewsWriterDeleteMessage(articleNum, _articles[articleNum].Id)); // Pirate
    }

    private void OnCreateButtonPressed()
    {
        // Pirate: another click before the reply must not queue a second draft.
        if (_waitingForDraft)
            return;

        _waitingForDraft = true;
        SendMessage(new NewsWriterRequestDraftMessage());
    }

    private void OnArticleDraftUpdated(string title, string content)
    {
        SendMessage(new NewsWriterSaveDraftMessage(title, content));
    }
}
