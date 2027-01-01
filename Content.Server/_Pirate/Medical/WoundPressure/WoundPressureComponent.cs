// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Server._Pirate.Medical.WoundPressure;

/// <summary>One hand can hold a given artery or apply general pressure to the whole patient.</summary>
[RegisterComponent]
public sealed partial class WoundPressureComponent : Component
{
    [DataField]
    public EntityUid Patient;

    [DataField]
    public EntityUid User;

    [DataField]
    public EntityUid HandItem;
}
