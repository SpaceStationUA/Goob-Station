// SPDX-License-Identifier: MIT

using Robust.Shared.Serialization;

namespace Content.Shared.CartridgeLoader.Cartridges;

[Serializable, NetSerializable]
public sealed class NewsReaderUiMessageEvent : CartridgeMessageEvent
{
    public readonly NewsReaderUiAction Action;

    public readonly Guid ArticleId; // Pirate

    public NewsReaderUiMessageEvent(NewsReaderUiAction action, Guid articleId)
    {
        ArticleId = articleId;
        Action = action;
    }
}

[Serializable, NetSerializable]
public enum NewsReaderUiAction
{
    Next,
    Prev,
    NotificationSwitch,
    // Pirate
    Like,
    Dislike,
    ViewPhoto,
}