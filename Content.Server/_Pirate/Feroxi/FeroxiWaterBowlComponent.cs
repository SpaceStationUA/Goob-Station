using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.Nutrition.Components;
using Content.Shared.Tools;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Server._Pirate.Feroxi;

/// <summary>
/// A head-worn bowl that automatically hydrates Feroxi from its water solution.
/// A hit to the wearer's head cracks it once and cuts the wearer.
/// </summary>
[RegisterComponent, Access(typeof(FeroxiWaterBowlSystem))]
public sealed partial class FeroxiWaterBowlComponent : Component
{
    /// <summary>
    /// Solution that holds the liquid.
    /// </summary>
    [DataField]
    public string Solution = "drink";

    /// <summary>
    /// The bowl keeps the wearer at this thirst threshold.
    /// </summary>
    [DataField]
    public ThirstThreshold TargetThreshold = ThirstThreshold.Okay;

    /// <summary>
    /// Amount of liquid sipped per update while the wearer is thirsty.
    /// </summary>
    [DataField]
    public FixedPoint2 SipAmount = FixedPoint2.New(5);

    [DataField]
    public TimeSpan UpdateInterval = TimeSpan.FromMinutes(2);

    [DataField]
    public FixedPoint2 CrackSlashDamage = FixedPoint2.New(5);

    [DataField]
    public SoundSpecifier CrackSound = new SoundPathSpecifier("/Audio/Effects/glass_crack1.ogg");

    [DataField]
    public ProtoId<ToolQualityPrototype> RepairToolQuality = "Welding";

    [DataField]
    public float RepairDelay = 2f;

    [DataField]
    public float RepairFuelCost = 5f;

    /// <summary>
    /// Set once the bowl has cracked. A cracked bowl no longer drinks for its wearer,
    /// but can be repaired with a welding tool.
    /// </summary>
    [DataField]
    public bool Cracked;

    public int CrackSerial;

    public DoAfterId? Repair;

    public TimeSpan NextUpdate;
}
