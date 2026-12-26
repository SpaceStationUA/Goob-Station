// SPDX-FileCopyrightText: 2024-2026 Starlight
// SPDX-License-Identifier: MIT
// Ported from ss14Starlight/space-station-14 #5700 (a20579381e35).

using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared._Pirate.Salvage.Ruins;

/// <summary>
/// Station map used as a source for procedural ruin chunk flood-fill.
/// </summary>
[Prototype]
public sealed partial class RuinMapPrototype : IPrototype
{
    [ViewVariables]
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    /// Path to the station map YAML whose floors/walls/windows are sampled.
    /// </summary>
    [DataField(required: true)]
    public ResPath MapPath;
}
