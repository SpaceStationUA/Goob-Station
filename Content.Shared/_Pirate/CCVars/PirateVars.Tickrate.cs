// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Configuration;

namespace Content.Shared._Pirate.CCVars;

public sealed partial class PirateVars
{
    /// <summary>
    /// Adapt net.tickrate during populated rounds. Disabling leaves the current rate under manual control.
    /// </summary>
    public static readonly CVarDef<bool> DynamicTickrateEnabled =
        CVarDef.Create("pirate.tickrate.enabled", true, CVar.SERVERONLY);

    /// <summary>
    /// Lower limit in TPS. Keep at or above physics.target_minimum_tickrate to avoid extra physics substeps.
    /// </summary>
    public static readonly CVarDef<int> DynamicTickrateMin =
        CVarDef.Create("pirate.tickrate.min", 20, CVar.SERVERONLY);

    /// <summary>
    /// Upper limit in TPS. Both limits are restricted to 10–120, with the maximum taking precedence.
    /// </summary>
    public static readonly CVarDef<int> DynamicTickrateMax =
        CVarDef.Create("pirate.tickrate.max", 45, CVar.SERVERONLY);
}
