// SPDX-License-Identifier: AGPL-3.0-or-later
// Starlight #5136, originally Cosmatic Drift #517.

using Robust.Shared.Prototypes;

namespace Content.Server._Pirate.Administration.DamageAlerts;

[RegisterComponent, EntityCategory("Spawner")]
public sealed partial class AdminDamageMarkerComponent : Component
{
    [DataField(required: true)] public EntProtoId Proto;
    [DataField] public ComponentRegistry Overrides = new();
}
