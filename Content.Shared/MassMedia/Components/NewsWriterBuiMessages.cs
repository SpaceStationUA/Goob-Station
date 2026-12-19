// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.MassMedia.Systems;
using Robust.Shared.Serialization;

namespace Content.Shared.MassMedia.Components;

[Serializable, NetSerializable]
public enum NewsWriterUiKey : byte
{
    Key
}

[Serializable, NetSerializable]
public sealed class NewsWriterBoundUserInterfaceState : BoundUserInterfaceState
{
    public readonly NewsArticle[] Articles;
    public readonly NetEntity? Photo; // Pirate
    public readonly bool PublishEnabled;
    public readonly TimeSpan NextPublish;

    public NewsWriterBoundUserInterfaceState(NewsArticle[] articles, bool publishEnabled, TimeSpan nextPublish, NetEntity? photo)
    {
        Photo = photo; // Pirate
        Articles = articles;
        PublishEnabled = publishEnabled;
        NextPublish = nextPublish;
    }
}

[Serializable, NetSerializable]
public sealed class NewsWriterPublishMessage : BoundUserInterfaceMessage
{
    public readonly string Title;
    public readonly string Content;
    public readonly NetEntity? Photo; // Pirate: reject stale attachments.

    public NewsWriterPublishMessage(string title, string content, NetEntity? photo)
    {
        Photo = photo;
        Title = title;
        Content = content;
    }
}

[Serializable, NetSerializable]
public sealed class NewsWriterDeleteMessage : BoundUserInterfaceMessage
{
    public readonly int ArticleNum;

    public readonly Guid ArticleId; // Pirate: reject stale deletions.

    public NewsWriterDeleteMessage(int num, Guid articleId)
    {
        ArticleId = articleId;
        ArticleNum = num;
    }
}

[Serializable, NetSerializable]
public sealed class NewsWriterArticlesRequestMessage : BoundUserInterfaceMessage
{
}

[Serializable, NetSerializable]
public sealed class NewsWriterSaveDraftMessage : BoundUserInterfaceMessage
{
    public readonly string DraftTitle;
    public readonly string DraftContent;

    public NewsWriterSaveDraftMessage(string draftTitle, string draftContent)
    {
        DraftTitle = draftTitle;
        DraftContent = draftContent;
    }
}

[Serializable, NetSerializable]
public sealed class NewsWriterRequestDraftMessage(int requestId) : BoundUserInterfaceMessage
{
    public readonly int RequestId = requestId; // Pirate
}

// Pirate: send the draft only to the editor that requested it.
[Serializable, NetSerializable]
public sealed class NewsWriterDraftMessage(int requestId, string title, string content) : BoundUserInterfaceMessage
{
    public readonly int RequestId = requestId;
    public readonly string Title = title;
    public readonly string Content = content;
}

// Pirate: keep the draft open when the attached card no longer matches.
[Serializable, NetSerializable]
public sealed class NewsWriterPublishedMessage : BoundUserInterfaceMessage;
