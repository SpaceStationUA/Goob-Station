// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Prototypes;

namespace Content.Pirate.Shared.LostMiner;

[RegisterComponent]
public sealed partial class LostMinerBolaComponent : Component
{
    [DataField]
    public float Lifetime = 60f;

    [DataField]
    public List<EntProtoId> DecayDrops = new();

    [ViewVariables]
    public TimeSpan DecayAt;

    [ViewVariables]
    public bool WasEnsnaring;
}
