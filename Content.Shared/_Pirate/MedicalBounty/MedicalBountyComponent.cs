// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._Pirate.MedicalBounty;

/// <summary>The client needs the marker for medical pod insertion. Settlement is server-side.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class MedicalBountyComponent : Component
{
    [DataField(serverOnly: true)]
    public ProtoId<MedicalBountyPrototype>? Bounty;

    [DataField(serverOnly: true)]
    public int? MaxBountyValue;

    public bool Redeemed;
}
