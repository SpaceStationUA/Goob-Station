// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Runtime.InteropServices;

namespace Content.Server._Pirate.Native;

internal static class BloodRuntime
{
    // Blood registers TLS destructors on pool threads. Keep one OS reference per
    // loaded module until process exit, even across system shutdown or a CVar change.
    private static readonly HashSet<nint> Modules = new();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int ReadTrap();

    public static bool TryBind(nint handle, string core, out ReadTrap readTrap)
    {
        // A standalone build without --rt-prefix exposes the original name.
        if (!NativeLibrary.TryGetExport(handle, core + "_last_trap_code", out var ptr) &&
            !NativeLibrary.TryGetExport(handle, "blood_last_trap_code", out ptr))
        {
            readTrap = null!;
            return false;
        }

        readTrap = Marshal.GetDelegateForFunctionPointer<ReadTrap>(ptr);
        return true;
    }

    public static void Retain(nint handle)
    {
        lock (Modules)
        {
            if (!Modules.Add(handle))
                NativeLibrary.Free(handle);
        }
    }
}
