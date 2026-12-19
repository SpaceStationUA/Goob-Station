// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Server._Pirate.Medical.WoundPressure;

/// <summary>Only one person can apply pressure to a patient at once.</summary>
[RegisterComponent]
public sealed partial class WoundPressureComponent : Component
{
    [DataField]
    public EntityUid User;

    [DataField]
    public EntityUid HandItem;
}
