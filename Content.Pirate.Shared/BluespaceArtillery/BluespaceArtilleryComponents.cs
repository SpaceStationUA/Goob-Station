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

/// <summary>
/// One of the three machines you build and link before the cannon is finalized
/// (generator = back, fusor = middle, bore = front). They are replaced by the cannon on assembly.
/// </summary>
[RegisterComponent]
public sealed partial class BluespaceArtilleryPartComponent : Component
{
    [DataField(required: true)]
    public BsaPartRole Role;

    /// <summary>Fusor the generator/bore was linked to with a multitool.</summary>
    [ViewVariables]
    public EntityUid? Fusor;
}

/// <summary>
/// The assembled 11x3 cannon. Impassable, cannot be unanchored or deconstructed.
/// Also carries the power receiver that charges the shot.
/// </summary>
[RegisterComponent]
public sealed partial class BluespaceArtilleryCannonComponent : Component
{
    /// <summary>Total power draw (W) while the cannon charges. Must fit the room's APC.</summary>
    [DataField]
    public float ChargingLoad = 30_000f;

    /// <summary>Power draw before charging started (restored afterwards).</summary>
    [ViewVariables]
    public float BaseLoad;

    /// <summary>Tile of the old fusor (grid-local). The muzzle is 7 tiles ahead of it.</summary>
    [ViewVariables]
    public Vector2i OriginTile;

    /// <summary>
    /// Vertical shift (tiles, + = up the screen) of the beam and the muzzle splash relative to the machine row,
    /// so they leave the barrel of the sprite instead of the tile centre. Tune it in the prototype.
    /// </summary>
    [DataField]
    public float BeamOffsetY = 0.4f;

    /// <summary>
    /// (1,0) = fires east, (-1,0) = fires west. Set by assembly; a cannon spawned ready-made (admin spawn,
    /// map) takes it from here, (0,0) meaning east.
    /// </summary>
    [DataField]
    public Vector2i Direction;

    /// <summary>
    /// Seconds between the beam leaving the muzzle and the blast at the target. The explosion waits until the
    /// beam is gone, so keep this equal to the TimedDespawn lifetime of BluespaceArtilleryBeam.
    /// </summary>
    [DataField]
    public float ImpactDelay = 3f;

    // ---- firing sequence. Lives here, not on the console, so rebuilding the console never resets it. ----

    /// <summary>Idle, Charging or Cooldown.</summary>
    [ViewVariables] public BsaStatus Phase = BsaStatus.Idle;

    [ViewVariables] public TimeSpan ChargeStart;
    [ViewVariables] public TimeSpan ChargeEnd;

    /// <summary>True once the beam has left the muzzle and only the blast at the target is left.</summary>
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

    /// <summary>When the current power outage started (null while powered).</summary>
    [ViewVariables] public TimeSpan? PowerLostAt;
}

/// <summary>
/// Stored on a multitool so it can "remember" the fusor between two clicks.
/// </summary>
[RegisterComponent]
public sealed partial class BluespaceArtilleryLinkBufferComponent : Component
{
    [ViewVariables]
    public EntityUid? Fusor;
}

/// <summary>
/// Control console of the cannon.
/// </summary>
[RegisterComponent]
public sealed partial class BluespaceArtilleryConsoleComponent : Component
{
    /// <summary>Max distance (tiles) between the console and the machines when assembling.</summary>
    [DataField]
    public float AssembleRange = 15f;

    [DataField]
    public EntProtoId CannonPrototype = "BluespaceArtilleryCannon";

    /// <summary>
    /// Played at the start of the charge. The shot happens at bsa.charge_time seconds, so the
    /// default 15 s lines up with the loudest part of the supplied sound.
    /// </summary>
    [DataField]
    public SoundSpecifier? ChargeSound;

    /// <summary>Mirror of the cannon's phase (Unassembled while no cannon is linked). The charge itself lives on the cannon.</summary>
    [ViewVariables] public BsaStatus Status = BsaStatus.Unassembled;
    [ViewVariables] public EntityUid? Cannon;

    [ViewVariables] public TimeSpan NextUiUpdate;
}

/// <summary>
/// Anything with this component shows up in the console's "GPS / beacon" target list.
/// Add it to your GPS prototype to make real GPS devices targetable.
/// </summary>
[RegisterComponent]
public sealed partial class BluespaceArtilleryTrackableComponent : Component
{
    [DataField]
    public bool Enabled = true;

    /// <summary>Label shown in the console. Falls back to the entity name when empty.</summary>
    [DataField]
    public string Label = string.Empty;
}
