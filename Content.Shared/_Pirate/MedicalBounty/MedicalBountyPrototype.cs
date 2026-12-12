// SPDX-License-Identifier: AGPL-3.0-or-later
// Adapted from Frontier Station's medical bounties.

using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Shared._Pirate.MedicalBounty;

[Prototype]
public sealed partial class MedicalBountyPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public int BaseReward;

    [DataField(required: true)]
    public Dictionary<ProtoId<DamageTypePrototype>, MedicalDamagePreset> DamageSets = new();

    [DataField]
    public Dictionary<ProtoId<ReagentPrototype>, MedicalReagentPreset> Reagents = new();

    [DataField("otherPenalty")]
    public int PenaltyPerOtherPoint = 25;

    [DataField]
    public int MaximumDamageToRedeem = 99;
}

[DataDefinition]
public partial record struct MedicalDamagePreset
{
    [DataField("min", required: true)]
    public int MinDamage;

    [DataField("max", required: true)]
    public int MaxDamage;

    [DataField("value", required: true)]
    public int ValuePerPoint;

    [DataField("penalty", required: true)]
    public int PenaltyPerPoint;
}

[DataDefinition]
public partial record struct MedicalReagentPreset
{
    [DataField("min", required: true)]
    public int MinQuantity;

    [DataField("max", required: true)]
    public int MaxQuantity;

    [DataField("value", required: true)]
    public int ValuePerPoint;
}
