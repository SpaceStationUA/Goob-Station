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

    /// <summary>
    /// Tick rate to use when the server has no connected players. Restricted to 10–120.
    /// </summary>
    public static readonly CVarDef<int> DynamicTickrateIdleRate =
        CVarDef.Create("pirate.tickrate.idle_rate", 15, CVar.SERVERONLY);

    /// <summary>
    /// Tick rate to use while players are connected outside of an active round. Restricted to 10–120.
    /// </summary>
    public static readonly CVarDef<int> DynamicTickrateLobbyRate =
        CVarDef.Create("pirate.tickrate.lobby_rate", 20, CVar.SERVERONLY);

    /// <summary>
    /// How long the server must stay empty or in the lobby before dropping to the idle/lobby tick rate.
    /// </summary>
    public static readonly CVarDef<int> DynamicTickrateIdleDelaySeconds =
        CVarDef.Create("pirate.tickrate.idle_delay_seconds", 30, CVar.SERVERONLY);
}
