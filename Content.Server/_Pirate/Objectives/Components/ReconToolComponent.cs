// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Server._Pirate.Objectives.Components;

[RegisterComponent]
public sealed partial class ReconToolComponent : Component
{
    [DataField]
    public EntityUid? Contract;

    [DataField]
    public TimeSpan ScanDuration = TimeSpan.FromSeconds(15);
}
