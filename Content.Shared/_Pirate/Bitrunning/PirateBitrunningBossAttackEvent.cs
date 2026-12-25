// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Bitrunning;

[Serializable, NetSerializable]
public enum PirateBitrunningBossVisuals : byte
{
    SawOpen,
    Airborne,
}

[Serializable, NetSerializable]
public enum PirateBitrunningBossEffect : byte
{
    Fire,
    Lava,
    Kinetic,
    Saw,
    Blood,
    Charge,
    DeathBolt,
    Blast,
    Ice,
    Slam,
}

[Serializable, NetSerializable]
public readonly record struct PirateBitrunningBossWarning(
    PirateBitrunningBossEffect Effect,
    Vector2i[] Tiles,
    TimeSpan Start,
    TimeSpan Impact);

// Send one packet per pattern, including delayed waves. Empty warnings cancel a defeated boss's attacks.
[Serializable, NetSerializable]
public sealed class PirateBitrunningBossAttackEvent(NetEntity grid, PirateBitrunningBossWarning[] warnings) : EntityEventArgs
{
    public readonly NetEntity Grid = grid;
    public readonly PirateBitrunningBossWarning[] Warnings = warnings;
}
