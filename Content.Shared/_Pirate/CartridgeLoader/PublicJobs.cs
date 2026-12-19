// SPDX-License-Identifier: AGPL-3.0-only
// Adapted from new-frontiers-14/frontier-station-14 b846abd5, public contracts.
using Content.Shared.CartridgeLoader;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.CartridgeLoader;

[Serializable, NetSerializable]
public enum PublicJobCategory : byte
{
    Vacancy,
    Construction,
    Service,
    Other,
}

[Serializable, NetSerializable]
public enum PublicJobsAction : byte
{
    Publish,
    Remove,
    Notifications,
    Refresh,
}

[Serializable, NetSerializable]
public sealed record PublicJob(Guid Id, PublicJobCategory Category, string Title, string Description, int Reward, string Author);

[Serializable, NetSerializable]
public sealed class PublicJobsUiState(List<PublicJob> jobs, HashSet<Guid> removable, bool notify, bool online) : BoundUserInterfaceState
{
    public readonly List<PublicJob> Jobs = jobs;
    public readonly HashSet<Guid> Removable = removable;
    public readonly bool Notify = notify;
    public readonly bool Online = online;
}

[Serializable, NetSerializable]
public sealed class PublicJobsMessage(
    PublicJobsAction action,
    Guid id = default,
    PublicJobCategory category = default,
    string title = "",
    string description = "",
    int reward = 0) : CartridgeMessageEvent
{
    public const int MaxNameLength = 32;
    public const int MaxDescriptionLength = 256;
    public const int MaxReward = 999999;

    public readonly PublicJobsAction Action = action;
    public readonly Guid Id = id;
    public readonly PublicJobCategory Category = category;
    public readonly string Title = title;
    public readonly string Description = description;
    public readonly int Reward = reward;
}
