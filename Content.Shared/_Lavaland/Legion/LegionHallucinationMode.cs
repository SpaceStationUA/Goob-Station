// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Serialization;

namespace Content.Shared._Lavaland.Legion;

[Serializable, NetSerializable]
public enum LegionHallucinationMode : byte
{
    Self = 0,

    Random = 1,

    Both = 2,
}
