// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Utility;
using Content.Shared.Objectives;
using Content.Shared.Roles;
using Content.Shared.Store;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom.Prototype.Array;

namespace Content.Pirate.Shared.Spy;

[Serializable, NetSerializable]
public sealed record SpyBounty(
    ProtoId<SpyBountyPrototype> BountyProto,
    string Name,
    string Description,
    SpriteSpecifier Sprite,
    string Reward,
    bool Claimed = false,
    bool Blocked = false);

[Serializable, NetSerializable]
public enum SpyBountyDifficulty : byte
{
    Easy,
    Medium,
    Hard,
}

/// <summary>
/// Defines a bounty for spy to steal
/// </summary>
[Prototype]
public sealed partial class SpyBountyPrototype : IPrototype, IInheritingPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [ParentDataField(typeof(AbstractPrototypeIdArraySerializer<SpyBountyPrototype>))]
    public string[]? Parents { get; private set; }

    [NeverPushInheritance, AbstractDataField]
    public bool Abstract { get; private set; }

    [DataField(required: true)]
    public SpyBountyDifficulty Difficulty;

    /// <summary>
    /// Spies with this job department won't be able to claim this bounty
    /// </summary>
    [DataField]
    public HashSet<ProtoId<DepartmentPrototype>>? DepartmentBlacklist;

    /// <summary>
    /// Spies with this job won't be able to claim this bounty
    /// </summary>
    [DataField]
    public HashSet<ProtoId<JobPrototype>>? JobBlacklist;

    /// <summary>
    /// Event that controls creation of this bounty
    /// </summary>
    [DataField(required: true, serverOnly: true)]
    public BaseSpyBountySelectorEvent Selector = default!;

    /// <summary>
    /// How long does scanning target takes
    /// </summary>
    [DataField]
    public TimeSpan TheftTime = TimeSpan.FromSeconds(3);

    /// <summary>
    /// If true, the bounty may appear again in future bounty refreshes after being claimed
    /// </summary>
    [DataField]
    public bool Repeatable;
}

/// <summary>
/// Reward that spy can get from bounties
/// Usually store listings are used as a reward but this can be too if you need custom weight, name/desc or being able
/// to give spy a selection of listings to choose from when collecting reward
/// </summary>
[Prototype]
public sealed partial class SpyRewardPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public SpyBountyDifficulty Difficulty;

    /// <summary>
    /// Spy will be able to select from these listings when collecting reward
    /// </summary>
    [DataField(required: true)]
    public List<ProtoId<ListingPrototype>> RewardSelection = new();

    /// <summary>
    /// Overrides name for reward in ui
    /// if null, first listing in RewardSelection will be used
    /// </summary>
    [DataField]
    public LocId? RewardNameOverride;

    /// <summary>
    /// Overrides desc for reward in ui
    /// if null, first listing in RewardSelection will be used
    /// </summary>
    [DataField]
    public LocId? RewardDescriptionOverride;

    /// <summary>
    /// More weight - more likely for reward to appear
    /// </summary>
    [DataField]
    public float Weight = 1f;

    /// <summary>
    /// Bounty rewards have a chance to never appear based on difficulty
    /// This overrides the default value
    /// </summary>
    [DataField]
    public float? RemoveFromPoolChanceOverride;
}

// Pirate: the server resolves selectors directly and keeps their target sets private.
[ImplicitDataDefinitionForInheritors]
public abstract partial class BaseSpyBountySelectorEvent;

public sealed partial class SpyStealTargetBountySelectorEvent : BaseSpyBountySelectorEvent
{
    [DataField(required: true)]
    public ProtoId<StealTargetGroupPrototype> StealTarget;
}

public sealed partial class SpyPrototypeBountySelectorEvent : BaseSpyBountySelectorEvent
{
    [DataField(required: true)]
    public List<EntProtoId> Protos = [];

    [DataField]
    public LocId? Description;
}

public sealed partial class SpySpecificEntityBountySelectorEvent : BaseSpyBountySelectorEvent
{
    [DataField(required: true)]
    public List<EntProtoId> Protos = [];
}

public sealed partial class SpyOrganBountySelectorEvent : BaseSpyBountySelectorEvent
{
    [DataField(required: true)]
    public List<string> ValidOrgans = [];

    [DataField]
    public HashSet<ProtoId<DepartmentPrototype>>? DepartmentWhitelist;

    [DataField]
    public HashSet<ProtoId<DepartmentPrototype>>? DepartmentBlacklist;
}
