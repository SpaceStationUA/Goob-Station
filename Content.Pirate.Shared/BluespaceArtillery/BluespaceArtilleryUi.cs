// SPDX-License-Identifier: AGPL-3.0-or-later
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Serialization;

namespace Content.Pirate.Shared.BluespaceArtillery;

[Serializable, NetSerializable]
public enum BsaUiKey : byte
{
    Key,
}

/// <summary>Standard = the big blast; Sniper = a very powerful strike confined to 3x3 tiles.</summary>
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
public sealed class BsaConsoleBoundUserInterfaceState : BoundUserInterfaceState
{
    public BsaStatus Status;
    public float ChargeProgress;       // 0..1
    public float CooldownRemaining;    // seconds
    public Vector2i CannonTile;        // fusor tile, grid-local
    public Vector2i Direction;         // cardinal unit vector, grid-local
    public List<BsaBeaconEntry> Beacons = new();
}

[Serializable, NetSerializable]
public sealed class BsaAssembleMessage : BoundUserInterfaceMessage
{
}

[Serializable, NetSerializable]
public sealed class BsaFireBeaconMessage : BoundUserInterfaceMessage
{
    public NetEntity Target;
    public BsaFireMode Mode;

    public BsaFireBeaconMessage(NetEntity target, BsaFireMode mode)
    {
        Target = target;
        Mode = mode;
    }
}
