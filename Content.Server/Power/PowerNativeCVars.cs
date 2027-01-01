// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
using Robust.Shared.Configuration;

namespace Content.Server.Power;

[CVarDefs]
public sealed class PowerNativeCVars
{
    /// <summary>
    /// Selects the PowerNet solver backend:
    /// 0 = original C# BatteryRampPegSolver + full ECS scans (default),
    /// 1 = shadow mode (C# baseline executes; Blood power-core runs on a snapshot and checks parity),
    /// 2 = Blood native retained SoA solver + dirty-list ECS dispatch,
    /// 3 = fair C# SoA solver control + dirty-list ECS dispatch.
    /// </summary>
    public static readonly CVarDef<int> PowerNative =
        CVarDef.Create("power.native", 0, CVar.SERVERONLY);

    /// <summary>
    /// Optional path to libpower_core. Falls back to POWER_CORE_LIB env var, native/, beside assembly, then Tools/native/power-core/.
    /// </summary>
    public static readonly CVarDef<string> PowerNativeLib =
        CVarDef.Create("power.native_lib", string.Empty, CVar.SERVERONLY);
}
