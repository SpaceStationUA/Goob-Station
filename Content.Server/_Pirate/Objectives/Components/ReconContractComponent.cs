// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Objectives;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._Pirate.Objectives.Components;

/// <summary>One assignment per issued gadget. The original office location is fixed at acceptance.</summary>
[RegisterComponent]
public sealed partial class ReconContractComponent : Component
{
    [DataField]
    public ProtoId<StealTargetGroupPrototype>? ScanTarget;

    [DataField]
    public EntProtoId? OfficeBeacon;

    [DataField]
    public EntityCoordinates? Office;

    [DataField]
    public EntityUid? Tool;

    [DataField]
    public EntityUid? Agent;
}
