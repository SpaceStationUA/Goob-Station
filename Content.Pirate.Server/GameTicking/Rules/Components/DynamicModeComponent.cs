// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Destructible.Thresholds;
using Content.Shared.EntityTable.Conditions;
using Robust.Shared.Prototypes;

namespace Content.Pirate.Server.GameTicking.Rules.Components;

[RegisterComponent, Access(typeof(DynamicModeSystem), typeof(DynamicModeMath))]
public sealed partial class DynamicModeComponent : Component
{
    [DataField]
    public float BudgetPerPlayer = 1.2f;

    [DataField]
    public float MinBudget = 8f;

    // Applies to ready players at round start and to living crew afterwards.
    [DataField]
    public int PlayersPerAntag = 8;

    [DataField]
    public int PlayersPerSecurity = 8;

    [DataField]
    public float SecurityBase = 0.6f;

    [DataField]
    public float SecurityScale = 0.4f;

    [DataField]
    public float SecurityMultiplierMin = 0.7f;

    [DataField]
    public float SecurityMultiplierMax = 1.2f;

    // Indexed by the number of ready medics; more medics than entries leave the budget unchanged.
    [DataField]
    public List<float> MedicalMultipliers = new();

    // Indexed by the number of antagonist types to draft.
    [DataField(required: true)]
    public List<float> TypeCountWeights = new();

    [DataField(required: true)]
    public List<DynamicAntagEntry> Antags = new();

    [DataField]
    public float TeamChance = 0.2f;

    [DataField]
    public List<DynamicTeamEntry> Teams = new();

    [DataField]
    public TimeSpan FirstPurchase = TimeSpan.FromMinutes(15);

    [DataField]
    public TimeSpan PurchaseInterval = TimeSpan.FromMinutes(5);

    [DataField]
    public MinMax FirstMediumMinutes = new(25, 30);

    [DataField]
    public MinMax MediumIntervalMinutes = new(20, 30);

    [DataField]
    public float MediumChance = 0.65f;

    [DataField]
    public List<DynamicThreatEntry> MediumThreats = new();

    [DataField]
    public MinMax FirstHeavyMinutes = new(50, 60);

    [DataField]
    public MinMax HeavyIntervalMinutes = new(30, 30);

    // Scaled down by how much of the threats' desired staff is missing.
    [DataField]
    public float HeavyChance = 0.25f;

    [DataField]
    public int HeavyMinSecurity = 3;

    [DataField]
    public List<DynamicThreatEntry> HeavyThreats = new();

    // Security staff kept busy by each living antagonist.
    [DataField]
    public float SecurityPerAntag = 0.5f;

    // Weight multipliers for each missing person.
    [DataField]
    public float MissingSecurityFactor = 0.6f;

    [DataField]
    public float MissingMedicalFactor = 0.8f;

    [DataField]
    public float MissingCrewFactor = 0.95f;

    [ViewVariables]
    public float Budget;

    [ViewVariables]
    public EntityUid? TeamRule;

    [ViewVariables]
    public EntityUid? HeavyRule;

    // The start had room for antagonists but nobody got a role, so the first purchase picks the type.
    [ViewVariables]
    public bool DraftLater;

    [ViewVariables]
    public Dictionary<EntityUid, DynamicAntagEntry> Drafted = new();

    [ViewVariables]
    public HashSet<EntProtoId> UsedThreats = new();

    [ViewVariables]
    public TimeSpan NextPurchase;

    [ViewVariables]
    public TimeSpan NextMedium;

    [ViewVariables]
    public TimeSpan NextHeavy;
}

[DataDefinition]
public sealed partial class DynamicAntagEntry
{
    [DataField(required: true)]
    public EntProtoId Rule;

    [DataField]
    public float Weight = 1f;

    [DataField]
    public float PurchaseWeight = 1f;

    [DataField]
    public int Cost = 10;

    [DataField]
    public int MinPlayers;

    [DataField]
    public int MinSecurity;

    [DataField]
    public int Max = 1;

    [DataField]
    public bool AllowMindshield;

    [DataField]
    public bool RemovedByMindshield;
}

[DataDefinition]
public sealed partial class DynamicTeamEntry
{
    [DataField(required: true)]
    public EntProtoId Rule;

    [DataField]
    public float Weight = 1f;

    [DataField]
    public int MinPlayers;

    [DataField]
    public int MinSecurity;

    [DataField]
    public int MinCommand;

    [DataField]
    public int MinCandidates = 1;
}

[DataDefinition]
public sealed partial class DynamicThreatEntry
{
    [DataField(required: true)]
    public EntProtoId Rule;

    [DataField]
    public float Weight = 1f;

    [DataField]
    public TimeSpan Earliest;

    // Missing staff only lowers the weight; missing ghosts block the threat.
    [DataField]
    public int Security;

    [DataField]
    public int Medical;

    [DataField]
    public int Crew;

    [DataField]
    public int Ghosts;

    [DataField]
    public List<EntityTableCondition> Conditions = new();
}
