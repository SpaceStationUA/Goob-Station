// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.PDA;
using Robust.Shared.GameStates;
using Robust.Shared.Audio;

namespace Content.Shared._Pirate.Spy;

/// <summary>
/// Added to pda, all spies can view and claim bounties through it
/// Other people can view it too but only if <see cref ="AvailableRewards"/> is not empty
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class SpyUplinkComponent : Component
{
    public override bool SessionSpecific => true;

    [AutoNetworkedField]
    public bool Unlocked;

    // Only the server needs the secret notes.
    [DataField]
    public Note[]? RingtoneCode;

    /// <summary>
    /// Rewards that are available for collection
    /// Either SpyRewardPrototype or ListingPrototype
    /// </summary>
    [DataField]
    public List<string> AvailableRewards = new();

    /// <summary>
    /// Mind of whoever owns it, used for examine info
    /// </summary>
    [DataField]
    public EntityUid? OwnerMind;

    /// <summary>
    /// Spy gamerule
    /// </summary>
    [DataField]
    public EntityUid? Rule;

    [DataField]
    public SoundSpecifier StealStartSound = new SoundPathSpecifier("/Audio/_Pirate/Spy/pshoom.ogg");

    [DataField]
    public SoundSpecifier StealEndSound = new SoundPathSpecifier("/Audio/_Pirate/Spy/wewewew.ogg");
}
