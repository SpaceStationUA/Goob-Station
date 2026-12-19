// SPDX-License-Identifier: MIT
// Adapted from Starlight #7042 for Pirate's photo cards.

namespace Content.Server._Pirate.MassMedia;

/// <summary>
/// Round-local media stays on the station and never travels in an article list or webhook.
/// Stable article IDs keep reactions and photos attached when earlier articles are deleted.
/// </summary>
[RegisterComponent]
public sealed partial class StationNewsMediaComponent : Component
{
    public readonly Dictionary<Guid, NewsArticleMedia> Entries = new();
}

public sealed class NewsArticleMedia(byte[]? photo)
{
    public readonly byte[]? Photo = photo;
    private readonly HashSet<EntityUid> _reacted = new();

    public int Likes { get; private set; }
    public int Dislikes { get; private set; }

    public bool HasReacted(EntityUid reader) => _reacted.Contains(reader);

    public bool TryReact(EntityUid reader, bool like)
    {
        if (!_reacted.Add(reader))
            return false;

        if (like)
            Likes++;
        else
            Dislikes++;
        return true;
    }
}
