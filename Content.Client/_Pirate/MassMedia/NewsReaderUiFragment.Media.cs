// SPDX-License-Identifier: MIT
// Adapted from Starlight #7042.

using Content.Shared.CartridgeLoader.Cartridges;

namespace Content.Client.CartridgeLoader.Cartridges;

public sealed partial class NewsReaderUiFragment
{
    public Guid ArticleId { get; private set; }
    public event Action<NewsReaderUiAction>? OnMediaAction;

    private void InitializeMedia()
    {
        Like.OnPressed += _ => OnMediaAction?.Invoke(NewsReaderUiAction.Like);
        Dislike.OnPressed += _ => OnMediaAction?.Invoke(NewsReaderUiAction.Dislike);
        ViewPhoto.OnPressed += _ => OnMediaAction?.Invoke(NewsReaderUiAction.ViewPhoto);
    }

    public void UpdateMedia(NewsReaderBoundUserInterfaceState state)
    {
        ArticleId = state.Article.Id;
        Media.Visible = true;
        ViewPhoto.Visible = state.HasPhoto;
        Like.Text = Loc.GetString("news-read-like", ("count", state.Likes));
        Dislike.Text = Loc.GetString("news-read-dislike", ("count", state.Dislikes));
        Like.Disabled = Dislike.Disabled = state.HasReacted;
    }
}
