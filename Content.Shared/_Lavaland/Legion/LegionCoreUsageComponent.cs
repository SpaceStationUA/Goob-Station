// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Shared._Lavaland.Legion;

[RegisterComponent]
public sealed partial class LegionCoreUsageComponent : Component
{
    public List<TimeSpan> Uses = new();
}
