// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace Content.Benchmarks;

// Temporary Linux clock for the paired benchmark.
internal static unsafe class DirectCompare
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Stamp { public long Seconds, Nanos; }

    [DllImport("libc", EntryPoint = "clock_gettime")]
    private static extern int ClockGetTime(int id, out Stamp instant);

    public static long Cpu(int clock = 3)
    {
        if (ClockGetTime(clock, out var stamp) != 0)
            return -1;
        return stamp.Seconds * 1_000_000_000L + stamp.Nanos;
    }

}
