// SPDX-License-Identifier: AGPL-3.0-or-later
// Adapted from Impstation's WallSpawnAnomalyComponent (c2fcd2beb948).

using Content.Shared.Anomaly;
using Robust.Shared.Prototypes;

namespace Content.Server._Pirate.Anomaly;

[RegisterComponent, Access(typeof(WallAnomalySystem))]
public sealed partial class WallSpawnAnomalyComponent : Component
{
    [DataField(required: true)]
    public List<WallSpawnSettingsEntry> Entries = new();
}

[DataRecord]
public partial record struct WallSpawnSettingsEntry()
{
    public EntProtoId Wall { get; set; }
    public AnomalySpawnSettings Settings { get; set; } = new();
}
