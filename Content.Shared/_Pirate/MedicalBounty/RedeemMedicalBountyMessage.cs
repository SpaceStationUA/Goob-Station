// SPDX-License-Identifier: AGPL-3.0-or-later
// Adapted from Frontier Station.

using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.MedicalBounty;

[Serializable, NetSerializable]
public sealed class RedeemMedicalBountyMessage : BoundUserInterfaceMessage
{
    public RedeemMedicalBountyMessage()
    {
    }
}
