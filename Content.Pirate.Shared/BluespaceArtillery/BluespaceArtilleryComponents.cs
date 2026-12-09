// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Generic;
using Robust.Shared.Audio;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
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

[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class BluespaceArtilleryCannonComponent : Component
{
    [DataField]
    public float ChargingLoad = 30_000f;

    [DataField]
    public float ChargingLoadRampTime = 10f;

    [ViewVariables]
    public float BaseLoad;

    [ViewVariables]
    public Vector2i OriginTile;

    [DataField]
    public float BeamOffsetY = 0.4f;

    [DataField]
    public Vector2i Direction;

    [DataField]
    public float ImpactDelay = 3f;

    [ViewVariables] public BsaStatus Phase = BsaStatus.Idle;

    [ViewVariables, AutoPausedField] public TimeSpan ChargeStart;
    [ViewVariables, AutoPausedField] public TimeSpan ChargeEnd;

    [ViewVariables] public bool BeamFired;
    [ViewVariables, AutoPausedField] public TimeSpan ImpactTime;
    [ViewVariables, AutoPausedField] public TimeSpan CooldownEnd;

    [ViewVariables] public EntityUid? ChargeAudio;
    [ViewVariables] public MapCoordinates? PendingTarget;
    [ViewVariables] public EntityUid? PendingUser;
    [ViewVariables] public string PendingLabel = string.Empty;
    [ViewVariables] public BsaFireMode PendingMode;

    [ViewVariables] public int OffsetX;
    [ViewVariables] public int OffsetY;

    [ViewVariables] public string PendingExplosionType = string.Empty;
    [ViewVariables] public float PendingTotal;
    [ViewVariables] public float PendingSlope;
    [ViewVariables] public float PendingMax;

    [ViewVariables, AutoPausedField] public TimeSpan? PowerLostAt;
}

[RegisterComponent]
public sealed partial class BluespaceArtilleryLinkBufferComponent : Component
{
    [ViewVariables]
    public EntityUid? Fusor;

    [ViewVariables]
    public EntityUid? Cannon;
}

[RegisterComponent]
public sealed partial class BluespaceArtilleryConsoleComponent : Component
{
    [DataField]
    public float AssembleRange = 15f;

    [DataField]
    public EntProtoId CannonPrototype = "BluespaceArtilleryCannon";

    [DataField]
    public int MaxCannons = 5;

    [DataField]
    public float LinkRange = 60f;

    [DataField]
    public SoundSpecifier? ChargeSound;

    [ViewVariables] public List<EntityUid> Cannons = new();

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
