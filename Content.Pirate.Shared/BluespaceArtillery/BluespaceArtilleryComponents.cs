// SPDX-License-Identifier: AGPL-3.0-or-later
using Robust.Shared.Audio;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.Manager.Attributes;
using Robust.Shared.ViewVariables;

namespace Content.Pirate.Shared.BluespaceArtillery;

[Serializable, NetSerializable]
public enum BsaPartRole : byte
{
    Generator,
    Fusor,
    Bore,
}

[Serializable, NetSerializable]
public enum BsaStatus : byte
{
    Unassembled,
    Idle,
    Charging,
    Cooldown,
}

[Serializable, NetSerializable]
public enum BsaCannonVisuals : byte
{
    Facing,
}

[Serializable, NetSerializable]
public enum BsaFacing : byte
{
    East,
    West,
}

[RegisterComponent]
public sealed partial class BluespaceArtilleryPartComponent : Component
{
    [DataField(required: true)]
    public BsaPartRole Role;

    [ViewVariables]
    public EntityUid? Fusor;
}

[RegisterComponent]
public sealed partial class BluespaceArtilleryCannonComponent : Component
{
    [DataField]
    public float ChargingLoad = 30_000f;

    [ViewVariables]
    public float BaseLoad;

    [ViewVariables]
    public Vector2i OriginTile;

    // Align the beam and muzzle splash with the barrel sprite.
    [DataField]
    public float BeamOffsetY = 0.4f;

    [DataField]
    public Vector2i Direction;

    // Keep equal to the beam prototype's TimedDespawn lifetime.
    [DataField]
    public float ImpactDelay = 3f;

    [ViewVariables] public BsaStatus Phase = BsaStatus.Idle;

    [ViewVariables] public TimeSpan ChargeStart;
    [ViewVariables] public TimeSpan ChargeEnd;

    [ViewVariables] public bool BeamFired;
    [ViewVariables] public TimeSpan ImpactTime;
    [ViewVariables] public TimeSpan CooldownEnd;

    [ViewVariables] public EntityUid? ChargeAudio;
    [ViewVariables] public MapCoordinates? PendingTarget;
    [ViewVariables] public EntityUid? PendingUser;
    [ViewVariables] public string PendingLabel = string.Empty;
    [ViewVariables] public BsaFireMode PendingMode;

    // Explosion settings validated when the charge starts, so the shot uses exactly what was accepted.
    [ViewVariables] public string PendingExplosionType = string.Empty;
    [ViewVariables] public float PendingTotal;
    [ViewVariables] public float PendingSlope;
    [ViewVariables] public float PendingMax;

    [ViewVariables] public TimeSpan? PowerLostAt;
}

[RegisterComponent]
public sealed partial class BluespaceArtilleryLinkBufferComponent : Component
{
    [ViewVariables]
    public EntityUid? Fusor;
}

[RegisterComponent]
public sealed partial class BluespaceArtilleryConsoleComponent : Component
{
    [DataField]
    public float AssembleRange = 15f;

    [DataField]
    public EntProtoId CannonPrototype = "BluespaceArtilleryCannon";

    [DataField]
    public SoundSpecifier? ChargeSound;

    [ViewVariables] public BsaStatus Status = BsaStatus.Unassembled;
    [ViewVariables] public EntityUid? Cannon;

    [ViewVariables] public TimeSpan NextUiUpdate;
}

[RegisterComponent]
public sealed partial class BluespaceArtilleryTrackableComponent : Component
{
    [DataField]
    public bool Enabled = true;

    [DataField]
    public string Label = string.Empty;
}
