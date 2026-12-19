// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate: OmuStation #1916.

using Content.Shared.Mind;
using Content.Shared.Objectives;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Administration.Objectives;

[Serializable, NetSerializable]
public sealed class ViewObjectivesWindowMessage(
    NetEntity target,
    string characterName,
    ProtoId<RoleTypePrototype> roleType,
    LocId? subtype,
    Dictionary<string, List<ObjectiveInfo>> objectives,
    List<AdminSacrificeTarget> targets) : EntityEventArgs
{
    public readonly NetEntity Target = target;
    public readonly string CharacterName = characterName;
    public readonly ProtoId<RoleTypePrototype> RoleType = roleType;
    public readonly LocId? Subtype = subtype;
    public readonly Dictionary<string, List<ObjectiveInfo>> Objectives = objectives;
    public readonly List<AdminSacrificeTarget> Targets = targets;
}

[Serializable, NetSerializable]
public sealed record AdminSacrificeTarget(NetEntity Entity, string Name, ProtoId<JobPrototype> Job);
