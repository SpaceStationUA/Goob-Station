// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Goobstation.Shared.GPS.Components;

[RegisterComponent, NetworkedComponent]
public sealed partial class GpsThreatSignatureComponent : Component
{
    [DataField]
    public string Label = "gps-threat-signature-label";

    [DataField]
    public EntProtoId Icon = "ToyFigurineSalvage";

    [DataField]
    public Color Color = Color.Yellow;

    [DataField]
    public float ShowRange = 30f;
}
