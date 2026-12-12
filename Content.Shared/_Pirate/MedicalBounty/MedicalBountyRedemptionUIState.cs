// SPDX-License-Identifier: AGPL-3.0-or-later
// Adapted from Frontier Station.

using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.MedicalBounty;

[Serializable, NetSerializable]
public enum MedicalBountyRedemptionUiKey : byte
{
    Key
}

[Serializable, NetSerializable]
public enum MedicalBountyRedemptionStatus : byte
{
    NoBody,
    NoBounty,
    TooDamaged,
    NotAlive,
    Valid,
}

[Serializable, NetSerializable]
public enum MedicalBountyRedemptionVisuals : byte
{
    Full
}

[Serializable, NetSerializable]
public sealed class MedicalBountyRedemptionUIState : BoundUserInterfaceState
{
    public int BountyValue { get; }
    public MedicalBountyRedemptionStatus BountyStatus { get; }

    public MedicalBountyRedemptionUIState(MedicalBountyRedemptionStatus bountyStatus, int bountyValue = 0)
    {
        BountyStatus = bountyStatus;
        BountyValue = bountyValue;
    }
}
