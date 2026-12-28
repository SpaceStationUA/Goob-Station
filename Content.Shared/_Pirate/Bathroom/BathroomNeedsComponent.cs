// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Alert;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._Pirate.Bathroom;

/// <summary>
/// Gives a mob a bladder and a bowel, both measured from 0 to <see cref="Max"/>.
/// The bladder only fills in mobs that get thirsty and the bowel only in mobs that get hungry.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
[Access(typeof(SharedBathroomNeedsSystem))]
public sealed partial class BathroomNeedsComponent : Component
{
    public const float Max = 100f;

    [DataField, AutoNetworkedField]
    public float Bladder;

    [DataField, AutoNetworkedField]
    public float Bowel;

    /// <summary>
    /// Swallowed drinks and food that have not reached the bladder and the bowel yet.
    /// </summary>
    [DataField]
    public float PendingBladder;

    [DataField]
    public float PendingBowel;

    /// <summary>
    /// Growth per second without eating or drinking: the first urge comes in about 40 and 60 minutes.
    /// </summary>
    [DataField]
    public float BladderRate = 0.021f;

    [DataField]
    public float BowelRate = 0.014f;

    /// <summary>
    /// How much one unit of a drink or food adds.
    /// </summary>
    [DataField]
    public float BladderPerUnit = 0.4f;

    [DataField]
    public float BowelPerUnit = 0.6f;

    /// <summary>
    /// How fast swallowed drinks and food are passed on, per second.
    /// </summary>
    [DataField]
    public float DigestionRate = 0.1f;

    /// <summary>
    /// Species differences. Apply to every way of filling up.
    /// </summary>
    [DataField]
    public float BladderMultiplier = 1f;

    [DataField]
    public float BowelMultiplier = 1f;

    /// <summary>
    /// The first warning. Going to the toilet from here on is rewarded.
    /// </summary>
    [DataField]
    public float UrgeThreshold = 50f;

    /// <summary>
    /// The stomach rumbles and the mob slows down from here on.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float StrongThreshold = 75f;

    /// <summary>
    /// Below this there is nothing to relieve.
    /// </summary>
    [DataField]
    public float MinToRelieve = 20f;

    [DataField, AutoNetworkedField]
    public float StrongSpeedModifier = 0.9f;

    [DataField, AutoNetworkedField]
    public float ReliefSpeedModifier = 1.08f;

    [DataField]
    public TimeSpan ReliefDuration = TimeSpan.FromMinutes(3);

    [DataField, AutoNetworkedField]
    public bool Relieved;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan ReliefEnd;

    [DataField]
    public TimeSpan BladderTime = TimeSpan.FromSeconds(5);

    [DataField]
    public TimeSpan BowelTime = TimeSpan.FromSeconds(15);

    [DataField]
    public TimeSpan UpdateInterval = TimeSpan.FromSeconds(1);

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextUpdate;

    [DataField]
    public TimeSpan RumbleInterval = TimeSpan.FromSeconds(90);

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextRumble;

    /// <summary>
    /// Shocks and explosions that deal at least this much damage can scare the mob.
    /// </summary>
    [DataField]
    public float FrightDamage = 15f;

    [DataField]
    public float FrightChance = 0.4f;

    [DataField]
    public float FrightMinBladder = 25f;

    [DataField]
    public bool Frightened;

    /// <summary>
    /// Whoever stays drunk for at least this much longer may have an accident without noticing.
    /// Takes about a full glass of vodka or three glasses of beer.
    /// </summary>
    [DataField]
    public TimeSpan DrunkThreshold = TimeSpan.FromSeconds(200);

    /// <summary>
    /// The chance of that at every check.
    /// </summary>
    [DataField]
    public float DrunkChance = 0.25f;

    [DataField]
    public TimeSpan DrunkInterval = TimeSpan.FromSeconds(30);

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextDrunkCheck;

    [DataField]
    public ProtoId<ReagentPrototype> UrineReagent = "PirateUrine";

    /// <summary>
    /// Units of urine per point of <see cref="Bladder"/>.
    /// </summary>
    [DataField]
    public float UrinePerPoint = 0.2f;

    /// <summary>
    /// Substances seen in the blood since the bladder was last emptied. They show up in the urine.
    /// </summary>
    [DataField]
    public HashSet<ProtoId<ReagentPrototype>> Traces = new();

    [DataField]
    public int MaxTraces = 15;

    [DataField]
    public FixedPoint2 TraceAmount = 0.1;

    /// <summary>
    /// Reagent groups that say nothing about poisoning or treatment.
    /// </summary>
    [DataField]
    public HashSet<string> IgnoredTraceGroups = new() { "Foods", "Drinks", "AlcoholicDrinks", "NonAlcoholicDrinks", "Biological" };

    [DataField]
    public EntProtoId DungPrototype = "PirateDung";

    [DataField]
    public ProtoId<AlertPrototype> Alert = "PirateBathroomNeeds";

    [DataField]
    public SoundSpecifier RumbleSound = new SoundPathSpecifier("/Audio/_Goobstation/Voice/Human/fart2.ogg", AudioParams.Default.WithVolume(-8f));

    [DataField]
    public SoundSpecifier BowelSound = new SoundPathSpecifier("/Audio/_Goobstation/Voice/Human/fart4.ogg", AudioParams.Default.WithVolume(-4f));

    [DataField]
    public SoundSpecifier BladderSound = new SoundPathSpecifier("/Audio/Effects/Fluids/splash.ogg", AudioParams.Default.WithVolume(-6f));

    [ViewVariables]
    public DoAfterId? DoAfter;

    public override bool SendOnlyToOwner => true;
}

/// <summary>
/// Layers of the alert's sprite view.
/// </summary>
public enum BathroomAlertLayers : byte
{
    BladderBack,
    BladderFill,
    BowelBack,
    BowelFill,
}
