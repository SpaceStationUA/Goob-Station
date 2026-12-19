// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Server._Pirate.Medical.WoundPressure;

/// <summary>Identifies the pressure hand independently from a simultaneous drag on the same patient.</summary>
[RegisterComponent]
public sealed partial class WoundPressureHandComponent : Component
{
    [DataField]
    public EntityUid Patient;
}
