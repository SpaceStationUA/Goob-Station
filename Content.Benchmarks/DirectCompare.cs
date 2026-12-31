// SPDX-License-Identifier: AGPL-3.0-or-later
#nullable enable
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace Content.Benchmarks;

// Temporary paired benchmark. Use the engine's existing test seam, leaving the engine untouched.
internal static unsafe class DirectCompare
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate long Planner(ulong meta, uint slots, ulong histories,
        ulong chunks, uint chunkCount, ulong contents, uint contentCount,
        byte* input, nuint length, byte* output, nuint capacity);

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

    private static readonly Planner Hook = Compare;
    private static Planner[] _plans = Array.Empty<Planner>();
    private static string[] _names = Array.Empty<string>();
    [ThreadStatic] private static byte[]? _scratch;
    private static long[] _cpu = Array.Empty<long>();
    private static long[] _cold = Array.Empty<long>();
    private static int[] _firstCalls = Array.Empty<int>();
    private static int _sequence;
    private static int _compared;
    private static int _bad;
    private static long _bytes;
    private static nint _original;
    private static nint[] _addresses = Array.Empty<nint>();
    internal static void Select(object pvs, int image) => Setter(pvs, _addresses[image]);

    public static void Start(object pvs, string variants)
    {
        _names = ("baseline " + variants).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        _plans = new Planner[_names.Length];
        _addresses = new nint[_names.Length];
        _cpu = new long[_names.Length];
        _cold = new long[_names.Length];
        _firstCalls = new int[_names.Length];
        for (var i = 0; i < _names.Length; i++)
        {
            var file = i == 0 ? Environment.GetEnvironmentVariable("PVS_CORE_LIB")! :
                Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP")!, _names[i], "libpvs_core.so");
            var proc = NativeLibrary.GetExport(NativeLibrary.Load(file), "pvs_core_plan_direct");
            _addresses[i] = proc;
            if (i == 0) _original = proc;
            if (i != 0 && proc == _original) throw new InvalidOperationException("Duplicate planner image");
            _plans[i] = Marshal.GetDelegateForFunctionPointer<Planner>(proc);
        }

        Setter(pvs, Marshal.GetFunctionPointerForDelegate(Hook));
        Console.WriteLine("PlannerLabels " + string.Join(' ', _names));
    }

    public static void Stop(object pvs) => Setter(pvs, _original);
    private static void Setter(object pvs, nint address) =>
        pvs.GetType().GetMethod("SetNativePlanDirectForTests", Flags)!.Invoke(pvs, new object[]{address});

    public static void Reset()
    {
        _compared = _bad = 0;
        _bytes = 0;
        Array.Clear(_cpu);
        Array.Clear(_cold);
        Array.Clear(_firstCalls);
    }

    public static void Report(string label, int block, int expected, bool log)
    {
        if (_bad != 0 || _compared != expected)
            throw new InvalidOperationException($"Parity {label} block {block}: {_bad} mismatches, {_compared}/{expected} complete.");
        if (log)
            Console.WriteLine($"PlannerCPU {label} {block} {_compared} {_bytes} {string.Join(',',_cpu)} {string.Join(',',_cold)} {string.Join(',',_firstCalls)}");
    }

    private static long Compare(ulong meta, uint slots, ulong histories, ulong chunks, uint chunkCount,
        ulong contents, uint contentCount, byte* input, nuint length, byte* output, nuint capacity)
    {
        try
        {
            var ticket = Interlocked.Increment(ref _sequence) - 1;
            var first = (ticket + ticket / 40) % _plans.Length;
            var needed = checked((int)capacity);
            if (_scratch == null || _scratch.Length < needed)
                _scratch = new byte[needed];
            var size = 0L;
            fixed (byte* scratch = _scratch)
            {
                for (var order = 0; order < _plans.Length; order++)
                {
                    var id = (first + order) % _plans.Length;
                    var next = _plans[id];
                    var target = order == 0 ? output : scratch;
                    var begin = Cpu();
                    var returned = next(meta, slots, histories, chunks, chunkCount, contents, contentCount, input, length, target, capacity);
                    var elapsed = Cpu() - begin;
                    if (order == 0) size = returned;
                    if (size != returned || size > needed || elapsed <= 0 || begin < 0 ||
                        (order != 0 && size > 0 && !new ReadOnlySpan<byte>(target, (int)size).SequenceEqual(new ReadOnlySpan<byte>(output, (int)size))))
                    {
                        Interlocked.Increment(ref _bad);
                        return -1;
                    }
                    if (returned > 0)
                    {
                        Interlocked.Add(ref _cpu[id], elapsed);
                        if (order == 0)
                        {
                            Interlocked.Add(ref _cold[id], elapsed);
                            Interlocked.Increment(ref _firstCalls[id]);
                        }
                    }
                }
            }
            if (size > 0)
            {
                Interlocked.Increment(ref _compared);
                Interlocked.Add(ref _bytes, size);
            }
            return size;
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex);
            Interlocked.Increment(ref _bad);
            return -1;
        }
    }
}
