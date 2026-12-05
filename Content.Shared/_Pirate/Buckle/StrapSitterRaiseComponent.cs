// SPDX-License-Identifier: MIT

using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.Buckle;
[RegisterComponent, NetworkedComponent]
public sealed partial class StrapSitterRaiseComponent : Component
{
    [DataField(required: true)]
    public int Pixels;
}
