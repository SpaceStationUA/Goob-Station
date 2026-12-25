// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.UnderFurniture;

[Serializable, NetSerializable]
public sealed class SetLookingUnderFurnitureEvent(bool enabled) : EntityEventArgs
{
    public readonly bool Enabled = enabled;
}

/// <summary>
/// Raised once a held item has been put down by the player and is at its final position.
/// </summary>
[ByRefEvent]
public readonly record struct HeldItemPutDownEvent(EntityUid User, EntityUid Item);
