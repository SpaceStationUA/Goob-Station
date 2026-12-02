// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Server._Pirate.Ghost.Roles.Components;

/// <summary>Checks eligibility for antagonist prototypes without assigning antagonist mind roles.</summary>
[RegisterComponent]
public sealed partial class GhostRoleRequiredAntagsComponent : Component
{
    [DataField(required: true)]
    public List<ProtoId<AntagPrototype>> Antags = new();
}
