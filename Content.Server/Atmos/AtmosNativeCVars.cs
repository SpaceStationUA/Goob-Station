// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Configuration;

namespace Content.Server.Atmos;

[CVarDefs]
public sealed class AtmosNativeCVars
{
    /// <summary>
    /// Controls the experimental Blood native Atmosphere/Temperature backend.
    /// 0 = disabled (exact C# baseline, default),
    /// 1 = shadow mode (C# baseline runs; Blood checks parity),
    /// 2 = Blood SoA cutover + fast paths (falls back to C# baseline on error),
    /// 3 = fair C# SoA control + fast paths (mirrors atmos-core op-for-op).
    /// </summary>
    public static readonly CVarDef<int> AtmosNative =
        CVarDef.Create("atmos.native", 0, CVar.SERVERONLY);

    /// <summary>
    /// Optional explicit path to libatmos_core.dylib / libatmos_core.so.
    /// Falls back to ATMOS_CORE_LIB env var, then beside assembly, then Tools/native/atmos-core/.
    /// </summary>
    public static readonly CVarDef<string> AtmosNativeLib =
        CVarDef.Create("atmos.native_lib", string.Empty, CVar.SERVERONLY);
}
