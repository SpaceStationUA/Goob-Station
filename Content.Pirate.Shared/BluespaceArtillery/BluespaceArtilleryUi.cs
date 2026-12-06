// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Generic;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Serialization;

namespace Content.Pirate.Shared.BluespaceArtillery;

[Serializable, NetSerializable]
public enum BsaUiKey : byte
{
    Key,
}

public static class BsaOffset
{
    public const int Max = 20;
}

[Serializable, NetSerializable]
public enum BsaFireMode : byte
{
    Standard,
    Sniper,
}

[Serializable, NetSerializable]
public sealed class BsaBeaconEntry
{
    public NetEntity Entity;
    public string Label;
    public string Position;

    public BsaBeaconEntry(NetEntity entity, string label, string position)
    {
        Entity = entity;
        Label = label;
        Position = position;
    }
}

[Serializable, NetSerializable]
public sealed class BsaCannonEntry
{
    public NetEntity Cannon;
    public BsaStatus Status;
    public float ChargeProgress;
    public float CooldownRemaining;
    public Vector2i CannonTile;
    public Vector2i Direction;
    public int OffsetX;
    public int OffsetY;
}

[Serializable, NetSerializable]
public sealed class BsaConsoleBoundUserInterfaceState : BoundUserInterfaceState
{
    public List<BsaCannonEntry> Cannons = new();
    public int MaxCannons;
    public List<BsaBeaconEntry> Beacons = new();
}

[Serializable, NetSerializable]
public sealed class BsaAssembleMessage : BoundUserInterfaceMessage
{
}

[Serializable, NetSerializable]
public sealed class BsaFireBeaconMessage : BoundUserInterfaceMessage
{
    public NetEntity Cannon;
    public NetEntity Target;
    public BsaFireMode Mode;

    public BsaFireBeaconMessage(NetEntity cannon, NetEntity target, BsaFireMode mode)
    {
        Cannon = cannon;
        Target = target;
        Mode = mode;
    }
}

[Serializable, NetSerializable]
public sealed class BsaChangeOffsetMessage : BoundUserInterfaceMessage
{
    public NetEntity Cannon;
    public int DeltaX;
    public int DeltaY;
    public bool Reset;

    public BsaChangeOffsetMessage(NetEntity cannon, int deltaX, int deltaY, bool reset = false)
    {
        Cannon = cannon;
        DeltaX = deltaX;
        DeltaY = deltaY;
        Reset = reset;
    }
}
