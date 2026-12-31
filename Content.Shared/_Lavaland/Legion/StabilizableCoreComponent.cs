// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._Lavaland.Legion;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class StabilizableCoreComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool Stabilized;

    [DataField]
    public TimeSpan DecayTime = TimeSpan.FromMinutes(5);

    [DataField, AutoNetworkedField]
    public TimeSpan DecayAt;

    [DataField]
    public EntProtoId InertProto = "LegionCoreInert";

    [DataField]
    public EntProtoId? DecayEffect = "EffectLegionCoreDestroyed";
}
