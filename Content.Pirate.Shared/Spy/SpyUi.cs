// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Content.Shared.Store;

namespace Content.Pirate.Shared.Spy;

[Serializable, NetSerializable]
public sealed class SpyUplinkRequestMessage : BoundUserInterfaceMessage;

// Pirate: the same PDA may be open to a spy and a bystander at once.
// Only send the viewer their own list, never the server's entity references.
[Serializable, NetSerializable]
public sealed class SpyUplinkDataMessage(List<SpyBounty>? bounties, TimeSpan? nextRefresh, List<string> rewards)
    : BoundUserInterfaceMessage
{
    public readonly List<SpyBounty>? Bounties = bounties;
    public readonly TimeSpan? NextRefresh = nextRefresh;
    public readonly List<string> Rewards = rewards;
}

[Serializable, NetSerializable]
public sealed class SpyRewardSelectedMessage(string id, ProtoId<ListingPrototype> listing) : BoundUserInterfaceMessage
{
    public string Id = id;

    public ProtoId<ListingPrototype> Listing = listing;
}

[Serializable, NetSerializable]
public enum SpyUplinkUiKey : byte
{
    Key,
}
