// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Server._Pirate.RemotePlushies;

[RegisterComponent]
public sealed partial class ToyRemoteComponent : Component
{
    [ViewVariables]
    public EntityUid? Toy;

    [ViewVariables]
    public EntityUid? Controller;

    [DataField]
    public float Range = 7f;
}
