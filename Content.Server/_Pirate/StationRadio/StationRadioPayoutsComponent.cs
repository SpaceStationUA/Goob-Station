// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Server._Pirate.StationRadio;

/// <summary>
/// Advertising cooldowns belong to the station receiving payment and survive replacing a studio server.
/// </summary>
[RegisterComponent]
public sealed partial class StationRadioPayoutsComponent : Component
{
    [ViewVariables]
    public TimeSpan? LastAdvertPaid;

    [ViewVariables]
    public readonly Dictionary<string, TimeSpan> AdsPaid = new();
}
