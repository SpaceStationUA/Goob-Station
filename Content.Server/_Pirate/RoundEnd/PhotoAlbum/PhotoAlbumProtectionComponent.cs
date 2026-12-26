// SPDX-FileCopyrightText: 2026 Corvax Team Contributors
// SPDX-FileCopyrightText: 2026 CyberLanos <cyber.lanos00@gmail.com>
//
// SPDX-License-Identifier: AGPL-3.0-only

namespace Content.Server._Pirate.RoundEnd.PhotoAlbum;

/// <summary>
/// Marks an item while it is protected by a photo album.
/// </summary>
[RegisterComponent]
public sealed partial class PhotoAlbumProtectionComponent : Component
{
    // Keep the original text server-side while the album is locked, including labels on fax copies.
    public (string Name, string Description)? HiddenMetadata;
}
