// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Configuration;

namespace Content.Server.NPC.Pathfinding;

[CVarDefs]
public sealed class PathfindingNativeCVars
{
    /// <summary>
    /// Controls the native Blood pathfinding backend.
    /// 0 = disabled (exact C# baseline, default),
    /// 1 = shadow mode (C# baseline runs; Blood checks parity),
    /// 2 = Blood native flat-graph cutover (falls back to C# baseline on error),
    /// 3 = fair C# SoA flat-graph control (mirrors path-core op-for-op).
    /// </summary>
    public static readonly CVarDef<int> PathNative =
        CVarDef.Create("path.native", 0, CVar.SERVERONLY);

    /// <summary>
    /// Optional explicit path to libpath_core.dylib / libpath_core.so.
    /// Falls back to PATH_CORE_LIB env var, then beside assembly, then Tools/native/path-core/.
    /// </summary>
    public static readonly CVarDef<string> PathNativeLib =
        CVarDef.Create("path.native_lib", string.Empty, CVar.SERVERONLY);
}
