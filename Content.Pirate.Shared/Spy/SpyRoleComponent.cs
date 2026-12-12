// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;
using Content.Shared.PDA;
using Content.Shared.Roles.Components;

namespace Content.Pirate.Shared.Spy;

/// <summary>
/// Mind role comp for spies
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class SpyRoleComponent : BaseMindRoleComponent
{
    /// <summary>
    /// Briefing for character menu
    /// </summary>
    [DataField]
    public string Briefing = string.Empty;

    /// <summary>
    /// Our uplink entity, used for examine info
    /// </summary>
    [DataField]
    public EntityUid? OwnedUplink;

    // Reuse the code on replacement PDAs so previously earned rewards stay recoverable.
    [DataField]
    public Note[]? RingtoneCode;

    /// <summary>
    /// Spy gamerule
    /// </summary>
    [DataField]
    public EntityUid? Rule;

    /// <summary>
    /// How many bounties did we claim
    /// Used for roundend manifest
    /// </summary>
    [DataField]
    public int ClaimedBounties;

    /// <summary>
    /// Time to create new uplink in new pda
    /// </summary>
    [DataField]
    public TimeSpan MakeUplinkTime = TimeSpan.FromSeconds(10);
}
