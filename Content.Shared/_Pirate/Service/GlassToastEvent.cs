// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Service;

// A single glass is raised as an invitation. A pair meet in the middle when it's accepted.
[Serializable, NetSerializable]
public sealed class GlassToastEvent(NetEntity user, NetEntity target, NetEntity glass, NetEntity? otherGlass)
    : EntityEventArgs
{
    public readonly NetEntity User = user;
    public readonly NetEntity Target = target;
    public readonly NetEntity Glass = glass;
    public readonly NetEntity? OtherGlass = otherGlass;
}
