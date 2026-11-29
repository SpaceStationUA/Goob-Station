// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.GunGame;

[Serializable, NetSerializable]
public readonly record struct GunGameLeader(string Name, int Stage);

[Serializable, NetSerializable]
public sealed class GunGameScoreEvent(GunGameLeader[] leaders, int stageCount) : EntityEventArgs
{
    public const int MaxLeaders = 3;

    public readonly GunGameLeader[] Leaders = leaders;
    public readonly int StageCount = stageCount;
}

[Serializable, NetSerializable]
public sealed class GunGameScoreClosedEvent : EntityEventArgs;
