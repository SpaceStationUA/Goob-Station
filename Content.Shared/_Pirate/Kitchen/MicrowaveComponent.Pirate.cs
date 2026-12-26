// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Shared.Kitchen.Components;

public sealed partial class MicrowaveComponent
{
    [DataField]
    public bool IceCreamMaker;

    public EntityUid? LastUser;
}
