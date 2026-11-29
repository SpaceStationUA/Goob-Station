// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Robust.Shared.Prototypes;

namespace Content.Shared.Maps;

public sealed partial class GameMapPrototype
{
    /// <summary>Grid-local changes when the map hosts Capture the Flag.</summary>
    [DataField]
    public CaptureTheFlagMapLayout? CaptureTheFlagLayout { get; private set; }
}

[DataDefinition]
public sealed partial class CaptureTheFlagMapLayout
{
    [DataField(required: true)]
    public Dictionary<EntProtoId, List<Vector2>> Place { get; private set; } = new();

    [DataField]
    public Dictionary<EntProtoId, List<Vector2>> Remove { get; private set; } = new();
}
