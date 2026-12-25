// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._Pirate.Bitrunning;

/// <summary>Only the appearance of a simulated outfit is shared. The item keeps its original effects.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class PirateBitrunnerProfileVisualComponent : Component
{
    [AutoNetworkedField]
    public EntProtoId? Clothing;
}
