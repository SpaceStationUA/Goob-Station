// SPDX-License-Identifier: MIT
// Adapted from Starlight #7042 for Pirate's photo cards.

using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.MassMedia;

[Serializable, NetSerializable]
public sealed class NewsArticlePhotoDataEvent(byte[] image, string title) : EntityEventArgs
{
    public readonly byte[] Image = image;
    public readonly string Title = title;
}
