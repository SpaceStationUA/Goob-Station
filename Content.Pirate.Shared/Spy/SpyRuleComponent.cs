// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.FixedPoint;
using Content.Shared.Random;
using Content.Shared.Store;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Pirate.Shared.Spy;

/// <summary>
/// One private board per rule. The server sends each viewer only the display data they can see.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class SpyRuleComponent : Component
{
    [DataField]
    public SoundSpecifier GreetSoundNotification = new SoundPathSpecifier("/Audio/_Pirate/Spy/spy.ogg");

    [DataField]
    public int NumBounties = 10;

    [DataField]
    public ProtoId<WeightedRandomPrototype> BountyPoolProto = "SpyBountyPool";

    [DataField]
    public TimeSpan RefreshTime = TimeSpan.FromMinutes(12);

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextRefresh;

    [DataField]
    public FixedPoint2 MaxCost = 100;

    /// <summary>
    /// Items offered as bounty rewards even when the shared board cannot buy them.
    /// </summary>
    [DataField]
    public List<ProtoId<ListingPrototype>> AdditionalListings = [];

    [DataField]
    public SortedDictionary<FixedPoint2, SpyBountyDifficulty> CostToDifficulty = new()
    {
        { 0, SpyBountyDifficulty.Easy },
        { 20, SpyBountyDifficulty.Medium },
        { 50, SpyBountyDifficulty.Hard },
    };

    [DataField]
    public Dictionary<SpyBountyDifficulty, float> ChancesToRemoveRewardFromPool = new()
    {
        { SpyBountyDifficulty.Easy, 0.25f },
        { SpyBountyDifficulty.Medium, 0.5f },
        { SpyBountyDifficulty.Hard, 1f },
    };

    public readonly Dictionary<SpyBountyDifficulty, Dictionary<string, float>> LootPool = new();
    public readonly Dictionary<ProtoId<SpyBountyPrototype>, float> BountyPool = new();
    public readonly HashSet<ProtoId<SpyBountyPrototype>> ClaimedBounties = new();
    public readonly Dictionary<ProtoId<SpyBountyPrototype>, SpyBounty> CurrentBounties = new();
    public readonly Dictionary<ProtoId<SpyBountyPrototype>, HashSet<EntityUid>> Targets = new();

    public int Generation;

    public void BeginRefresh(TimeSpan now)
    {
        Generation++;
        CurrentBounties.Clear();
        Targets.Clear();
        NextRefresh = now + RefreshTime;
    }

    /// <summary>
    /// Reserve the bounty before any effects run. A scan finishing after a reroll
    /// must fail even if the same repeatable target appeared on the new board.
    /// </summary>
    public bool TryClaim(ProtoId<SpyBountyPrototype> id, int generation, TimeSpan now)
    {
        if (generation != Generation || now >= NextRefresh ||
            !CurrentBounties.TryGetValue(id, out var bounty) || bounty.Claimed)
            return false;

        CurrentBounties[id] = bounty with { Claimed = true };
        ClaimedBounties.Add(id);
        return true;
    }
}
