using System.Numerics;
using Content.Shared.Damage;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.Pirate.Server.Brimdemon;

[RegisterComponent]
public sealed partial class BrimdemonComponent : Component
{
    [DataField] public int BeamRange = 10;
    [DataField] public int MaxBeamRange = 16;
    [DataField] public int FireDistance = 12;
    [DataField] public int MinDistance = 2;
    [DataField] public float ChargeTime = 1f;
    [DataField] public float AimLead = 0.4f;
    [DataField] public float TurnScaleAtMax = 1.4f;

    [DataField] public float IdleLightEnergy = 1.1f;
    [DataField] public float PeakLightEnergy = 3f;
    [DataField] public float BeamTimeMin = 2f;
    [DataField] public float BeamTimeMax = 5f;
    [DataField] public float Cooldown = 1.5f;
    [DataField] public float TickInterval = 0.2f;
    [DataField] public float BurstDelay = 1.9f;

    [DataField] public float BeamHalfWidth = 0.5f;
    [DataField] public float PreferredDistance = 6f;
    [DataField] public float SecondPhaseDamage = 210f;

    [DataField] public float FirstTurnSpeed = 30f;
    [DataField] public float FirstArc = 90f;
    [DataField] public float SecondTurnSpeed = 40f;
    [DataField] public float SecondArc = 120f;

    [DataField(required: true)] public DamageSpecifier SecondHitDamage = default!;
    [DataField(required: true)] public DamageSpecifier SecondTickDamage = default!;

    [DataField] public float RampPerSecond = 1f;
    [DataField] public float RampMax = 5f;
    [DataField] public float RampGap = 0.5f;
    [DataField] public float TurnAcceleration = 70f;
    [DataField] public float FacingHysteresis = 60f;
    [DataField] public float FiringSpeedMultiplier = 0.13f;

    [DataField] public float ScreamTriggerRange = 1.4f;
    [DataField] public float ScreamRange = 3.5f;
    [DataField] public float ScreamWindup = 0.35f;
    [DataField] public float ScreamCooldown = 4f;
    [DataField] public float ScreamPush = 2.5f;
    [DataField] public float ScreamSpeed = 6f;
    [DataField] public SoundSpecifier ScreamSound = new SoundPathSpecifier("/Audio/Effects/demon_attack1.ogg");


    [DataField(required: true)] public DamageSpecifier WallDamage = default!;
    [DataField(required: true)] public DamageSpecifier OreDamage = default!;
    [DataField] public float RetractTime = 0.7f;
    [DataField] public List<string> BreakableProtos = new() { "WallRock" };

    public bool Retracting;
    public TimeSpan RetractStart;
    public float BeamDuration;
    public float AimVelocity;
    public readonly Dictionary<EntityUid, BrimdemonExposure> Exposure = new();
    public Angle Facing;
    public bool ScreamPending;
    public TimeSpan ScreamAt;
    public TimeSpan NextScream;

    [DataField] public float StrafeStep = 2.5f;
    [DataField] public float StrafeFlipMin = 1.2f;
    [DataField] public float StrafeFlipMax = 3f;
    public float StrafeSign = 1f;
    public TimeSpan NextStrafeFlip;

    public Angle FireAim;

    [DataField] public List<BrimdemonChargeSound> ChargeSounds = new()
    {
        new() { Sound = new SoundPathSpecifier("/Audio/Effects/tesla_consume.ogg"), Length = 1.3f },
    };
    public EntityUid? ChargeStream;
    public bool SecondPhase;

    [DataField(required: true)] public DamageSpecifier BeamHitDamage = default!;
    [DataField(required: true)] public DamageSpecifier BeamTickDamage = default!;
    [DataField(required: true)] public DamageSpecifier BurstDamage = default!;

    [DataField] public EntProtoId BeamStart = "BrimdemonBeamStart";
    [DataField] public EntProtoId BeamMid = "BrimdemonBeamMid";
    [DataField] public EntProtoId BeamMidLit = "BrimdemonBeamMidLit";
    [DataField] public EntProtoId BeamEnd = "BrimdemonBeamEnd";

    [DataField] public SoundSpecifier FireSound = new SoundPathSpecifier("/Audio/_Pirate/Brimdemon/brimdemon.ogg");
    [DataField] public SoundSpecifier DeathSound = new SoundPathSpecifier("/Audio/Effects/demon_dies.ogg");
    [DataField] public SoundSpecifier BurstSound = new SoundPathSpecifier("/Audio/Effects/pop.ogg");

    public bool Charging;
    public bool Firing;
    public Angle Aim;
    public EntityUid Target;
    public MapId Map;
    public Vector2 Origin;
    public TimeSpan PhaseEnd;
    public TimeSpan NextTick;
    public TimeSpan NextBeam;
    public TimeSpan? BurstAt;
    public TimeSpan ChargeStart;
    public float ChargeDuration;
    public float Range;
    public float TurnScale = 1f;
    public readonly List<BrimdemonBeam> Beams = new();
}

public sealed class BrimdemonExposure
{
    public TimeSpan Start;
    public TimeSpan Last;
}

public sealed class BrimdemonBeam
{
    public Angle Offset;
    public int Length;
    public EntityUid? Blocker;
    public int FullLength;
    public int Cap = int.MaxValue;
    public readonly List<EntityUid> Segments = new();
}

[DataDefinition]
public sealed partial class BrimdemonChargeSound
{
    [DataField] public SoundSpecifier Sound = default!;
    [DataField] public float Length;
}
