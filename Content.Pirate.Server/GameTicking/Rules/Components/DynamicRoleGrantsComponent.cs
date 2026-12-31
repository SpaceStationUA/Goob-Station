// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Pirate.Server.GameTicking.Rules.Components;

// Remembers what a drafted rule gave to each mind, so a mindshield takes back only that.
[RegisterComponent, Access(typeof(DynamicModeSystem))]
public sealed partial class DynamicRoleGrantsComponent : Component
{
    [ViewVariables]
    public HashSet<EntityUid> PreviousObjectives = new();

    [ViewVariables]
    public Dictionary<EntityUid, List<EntityUid>> Objectives = new();

    [ViewVariables]
    public Dictionary<EntityUid, HashSet<EntityUid>> Uplinks = new();
}
