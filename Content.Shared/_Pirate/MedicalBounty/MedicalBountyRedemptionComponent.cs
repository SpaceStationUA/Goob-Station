// SPDX-License-Identifier: AGPL-3.0-or-later
// Adapted from Frontier Station.

using Content.Shared.Cargo.Prototypes;
using Robust.Shared.Prototypes;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.MedicalBounty;

/// <summary>
/// This is used on machines that can be used to redeem medical bounties.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class MedicalBountyRedemptionComponent : Component
{
    /// <summary>
    /// The name of the container that holds medical bounties to be redeemed.
    /// </summary>
    [DataField(required: true)]
    public string BodyContainer = default!;

    /// <summary>
    /// The sound that plays when a medical bounty is redeemed successfully.
    /// </summary>
    [DataField]
    public SoundSpecifier RedeemSound = new SoundPathSpecifier("/Audio/Effects/Cargo/ping.ogg");

    /// <summary>
    /// The sound that plays when a medical bounty is unsuccessfully redeemed.
    /// </summary>
    [DataField]
    public SoundSpecifier DenySound = new SoundPathSpecifier("/Audio/Effects/Cargo/buzz_sigh.ogg");

    [DataField]
    public Dictionary<ProtoId<CargoAccountPrototype>, float> TaxAccounts = new();
}
