// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Damage;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Pirate.Shared.LostMiner;

[DataDefinition]
public sealed partial class LostMinerStage
{
    [DataField]
    public float Damage;

    [DataField]
    public float SpeedMultiplier = 1f;

    [DataField]
    public List<string> Shouts = new();
}

[DataDefinition]
public sealed partial class LostMinerUpgradeDrop
{
    [DataField(required: true)]
    public EntProtoId Id;

    [DataField]
    public float Chance = 1f;

    [DataField]
    public List<EntProtoId> FailDrops = new();

    [DataField]
    public EntProtoId? FailEffect;
}

[DataDefinition]
public sealed partial class LostMinerUpgradeOption
{
    [DataField(required: true)]
    public EntProtoId Id;

    [DataField]
    public float Weight = 1f;
}

[DataDefinition]
public sealed partial class LostMinerUpgradeChoice
{
    [DataField]
    public List<LostMinerUpgradeOption> Options = new();

    [DataField]
    public float NoneWeight;
}

[DataDefinition]
public sealed partial class LostMinerDrop
{
    [DataField(required: true)]
    public EntProtoId Id;

    [DataField]
    public List<LostMinerUpgradeDrop> Upgrades = new();

    [DataField]
    public List<LostMinerUpgradeChoice> UpgradeChoices = new();
}

[RegisterComponent]
public sealed partial class LostMinerComponent : Component
{
    [DataField]
    public EntProtoId MarkerProjectile = "BulletLostMinerMarker";

    [DataField]
    public float MarkerMinRange = 2.5f;

    [DataField]
    public float MarkerMaxRange = 12f;

    [DataField]
    public float MarkerSpeed = 25f;

    [DataField]
    public TimeSpan MarkerCooldown = TimeSpan.FromSeconds(5);

    [DataField]
    public SoundSpecifier? MarkerSound;

    [DataField]
    public EntProtoId BolaProto = "BolaLostMiner";

    [DataField]
    public float BolaMinRange = 3f;

    [DataField]
    public float BolaMaxRange = 9f;

    [DataField]
    public float BolaSpeed = 12f;

    [DataField]
    public float BolaWindup = 0.6f;

    [DataField]
    public float PoseResetDelay = 0.7f;

    [DataField]
    public float BolaCooldownMin = 9f;

    [DataField]
    public float BolaCooldownMax = 15f;

    [DataField]
    public float BolaSpawnOffset = 0.9f;

    [DataField]
    public SoundSpecifier? BolaSound;

    [DataField]
    public TimeSpan GlobalActionDelay = TimeSpan.FromSeconds(1.2);

    [DataField]
    public EntProtoId RepeaterProjectile = "BulletLostMinerRepeater";

    [DataField]
    public float RepeaterMinRange = 5f;

    [DataField]
    public float RepeaterMaxRange = 14f;

    [DataField]
    public float RepeaterSpeed = 30f;

    [DataField]
    public int RepeaterBurst = 3;

    [DataField]
    public float RepeaterShotInterval = 0.3f;

    [DataField]
    public float RepeaterDrawTime = 0.6f;

    [DataField]
    public float RepeaterHolsterDelay = 0.6f;

    [DataField]
    public TimeSpan RepeaterCooldown = TimeSpan.FromSeconds(7);

    [DataField]
    public float RepeaterSpread = 6f;

    [DataField]
    public float ChaseCloseRange = 3f;

    [DataField]
    public float ChaseFailMin = 4f;

    [DataField]
    public float ChaseFailMax = 7f;

    [DataField]
    public SoundSpecifier? RepeaterSound;

    [DataField]
    public List<LostMinerStage> Stages = new();

    [DataField]
    public float BurstDamageMin = 30f;

    [DataField]
    public float BurstDamageMax = 50f;

    [DataField]
    public float BurstDuration = 4f;

    [DataField]
    public float BurstSpeedMultiplier = 1.4f;

    [DataField]
    public float ShoutCooldownMin = 5f;

    [DataField]
    public float ShoutCooldownMax = 10f;

    [DataField]
    public List<string> BurstShouts = new();

    [DataField]
    public SoundSpecifier? LaughSound;

    [DataField]
    public List<SoundSpecifier> RageLaughSounds = new();

    [DataField]
    public int RageLaughStage = 2;

    [DataField]
    public float MeleeTakenMultiplier = 2f;

    [DataField]
    public float RangedTakenMultiplier = 0.65f;

    [DataField]
    public float TargetRadius = 20f;

    [DataField]
    public float TargetPickInterval = 0.5f;

    [DataField]
    public float AttackerMemory = 8f;

    [DataField]
    public float RegenDelay = 6f;

    [DataField]
    public float RegenPerSecond = 2f;

    [DataField]
    public float RegenInterval = 0.5f;

    [DataField]
    public List<string> StripComponents = new();

    [DataField]
    public List<LostMinerDrop> DeathDrops = new();

    [DataField]
    public float DustDelay = 120f;

    [DataField]
    public EntProtoId DustProto = "Ash";

    [ViewVariables]
    public TimeSpan NextMarker;

    [ViewVariables]
    public TimeSpan NextBola;

    [ViewVariables]
    public TimeSpan NextRepeater;

    [ViewVariables]
    public TimeSpan NextAction;

    [ViewVariables]
    public TimeSpan NextShoutAt;

    [ViewVariables]
    public string LastShout = string.Empty;

    [ViewVariables]
    public DamageSpecifier DamageTaken = new();

    [ViewVariables]
    public TimeSpan LastDamageAt;

    [ViewVariables]
    public TimeSpan NextRegen;

    [ViewVariables]
    public TimeSpan NextTargetPick;

    [ViewVariables]
    public EntityUid PreferredTarget;

    [ViewVariables]
    public EntityUid LastAttacker;

    [ViewVariables]
    public TimeSpan LastAttackerAt;

    [ViewVariables]
    public EntityUid ChaseTarget;

    [ViewVariables]
    public TimeSpan ChaseSince;

    [ViewVariables]
    public float ChaseThreshold;

    [ViewVariables]
    public bool Stripped;

    [ViewVariables]
    public bool Dropped;

    [ViewVariables]
    public TimeSpan DustAt;

    [ViewVariables]
    public bool BolaPending;

    [ViewVariables]
    public TimeSpan BolaWindupEnd;

    [ViewVariables]
    public EntityUid BolaTarget;

    [ViewVariables]
    public bool RepeaterActive;

    [ViewVariables]
    public int RepeaterShotsLeft;

    [ViewVariables]
    public TimeSpan RepeaterNextShot;

    [ViewVariables]
    public EntityUid RepeaterTarget;

    [ViewVariables]
    public LostMinerPose Pose = LostMinerPose.TwoHand;

    [ViewVariables]
    public TimeSpan PoseResetAt;

    [ViewVariables]
    public int Stage = -1;

    [ViewVariables]
    public float BurstAccum;

    [ViewVariables]
    public float BurstNeeded;

    [ViewVariables]
    public bool BurstActive;

    [ViewVariables]
    public TimeSpan BurstEnd;
}
