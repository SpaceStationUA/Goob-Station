// SPDX-License-Identifier: MIT

namespace Content.Server.Spreader;

[RegisterComponent]
public sealed partial class SpreaderGridComponent : Component
{
    // Pirate: keep the reusable budget with its grid, even on idle ticks.
    internal int[] SpreadBudget = [];

    [DataField]
    public float UpdateAccumulator = SpreaderSystem.SpreadCooldownSeconds;
}