// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Serialization;

namespace Content.Pirate.Shared.LostMiner;

[Serializable, NetSerializable]
public enum LostMinerVisuals : byte
{
    Pose,
}

[Serializable, NetSerializable]
public enum LostMinerPose : byte
{
    TwoHand,

    OneHand,

    Repeater,
}
