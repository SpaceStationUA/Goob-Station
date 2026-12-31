# SPDX-License-Identifier: AGPL-3.0-or-later
"""Instrument the runner only. Every marker is invoked after all finalizers have succeeded."""
from pathlib import Path
import sys

src = Path(sys.argv[1])
s = src.read_text()
blood = Path('Tools/native/pvs-core/direct.blood')
for name, n in [('linear',1), ('four',4)]:
    rows = [f'''
// Runner-only marker, separated from the read-only planning ABI.
@export("pvs_core_bench_commit_{name}")
pub fn pvs_core_bench_commit_{name}(data_ptr: u64, slots: u32, ids_ptr: u64, count: u32, tick: u32) -> i32 {{
    if count == 0u32 {{
        return 0i32
    }}
    if data_ptr == 0u64 || ids_ptr == 0u64 {{
        return -1i32
    }}
    provide {{ std.Unsafe }} {{
        let ids = std.ffi.Ptr.from_raw<u32>(ids_ptr)
        let history = std.ffi.MutPtr.from_raw<u32>(data_ptr)
        let total = count.to_u64()
        let at = 0u64
''']
    if n > 1:
        rows.append('        while at + 4u64 <= total {\n')
        for i in range(n):
            rows.append(f'            let id{i} = ids.read_at(at + {i}u64)\n')
        rows.append('            if '+' || '.join(f'id{i} >= slots' for i in range(n))+' {\n                return -1i32\n            }\n')
        for i in range(n):
            rows.append(f'            history.write_at(id{i}.to_u64() * 4u64, tick)\n')
        rows.append('            at += 4u64\n        }\n')
    rows.append('''        while at < total {
            let idx = ids.read_at(at)
            if idx >= slots {
                return -1i32
            }
            history.write_at(idx.to_u64() * 4u64, tick)
            at += 1u64
        }
        0i32
    }
}
''')
    with blood.open('a') as f: f.write(''.join(rows))

helpers = '''
    private int _benchCommit = 0;
    private bool _benchAudit = false;
    private readonly long[] _benchCommitTimes = new long[3];
    private unsafe delegate* unmanaged[Cdecl]<ulong,uint,ulong,uint,uint,int> _benchLinear;
    private unsafe delegate* unmanaged[Cdecl]<ulong,uint,ulong,uint,uint,int> _benchFour;
    [StructLayout(LayoutKind.Sequential)]
    private struct BenchTime { public long Seconds, Nanos; }

    [DllImport("libc", EntryPoint = "clock_gettime")]
    private static extern int BenchReadClock(int clock, out BenchTime stamp);

    private static long CommitClock()
    {
        if (BenchReadClock(2, out var stamp) != 0)
            throw new InvalidOperationException("No CPU clock");
        return stamp.Seconds * 1_000_000_000L + stamp.Nanos;
    }

    private static void Linear(Span<PvsData> history, Span<PvsIndex> visible, GameTick tick)
    {
        foreach (var index in visible)
            history[index.Index].LastSeen = tick;
    }

    private static void Grouped(Span<PvsData> history, Span<PvsIndex> visible, GameTick tick)
    {
        while (visible.Length >= 8)
        {
            history[visible[0].Index].LastSeen = tick;
            history[visible[1].Index].LastSeen = tick;
            history[visible[2].Index].LastSeen = tick;
            history[visible[3].Index].LastSeen = tick;
            history[visible[4].Index].LastSeen = tick;
            history[visible[5].Index].LastSeen = tick;
            history[visible[6].Index].LastSeen = tick;
            history[visible[7].Index].LastSeen = tick;
            visible = visible[8..];
        }
        foreach (var index in visible)
            history[index.Index].LastSeen = tick;
    }

    private static unsafe void Ahead(Span<PvsData> history, Span<PvsIndex> visible, GameTick tick)
    {
        var i = 0;
        if (System.Runtime.Intrinsics.X86.Sse.IsSupported)
        {
            fixed (PvsData* start = history)
            {
                for (; i < visible.Length - 16; i++)
                {
                    var ahead = visible[i + 16].Index;
                    if ((uint)ahead >= (uint)history.Length)
                        throw new IndexOutOfRangeException();
                    System.Runtime.Intrinsics.X86.Sse.Prefetch0(start + ahead);
                    history[visible[i].Index].LastSeen = tick;
                }
            }
        }
        for (; i < visible.Length; i++)
            history[visible[i].Index].LastSeen = tick;
    }

    private unsafe void MarkForBench(int mode, Span<PvsData> history, Span<PvsIndex> visible, GameTick tick)
    {
        switch (mode)
        {
            case 0: Linear(history, visible, tick); return;
            case 1: Grouped(history, visible, tick); return;
            case 2: Ahead(history, visible, tick); return;
            case 3:
            case 4:
                var fn = mode == 3 ? _benchLinear : _benchFour;
                fixed (PvsData* data = history)
                fixed (PvsIndex* ids = visible)
                {
                    if (fn((ulong)data, (uint)history.Length, (ulong)ids, (uint)visible.Length, tick.Value) != 0)
                        throw new IndexOutOfRangeException();
                }
                return;
            default: throw new InvalidOperationException();
        }
    }

    private void ParallelMark(PvsSession[] sessions, GameTick tick)
    {
        Parallel.For(0, sessions.Length, _nativeParallelOptions, si =>
        {
            var session = sessions[si];
            Linear(session.DataMemory.GetSpan(), CollectionsMarshal.AsSpan(session.ToSend), tick);
        });
    }

    private unsafe void BenchProveCommit()
    {
        if (Unsafe.SizeOf<PvsData>() != 16 || Unsafe.SizeOf<PvsIndex>() != 4 ||
            Marshal.OffsetOf<PvsData>(nameof(PvsData.LastSeen)) != IntPtr.Zero)
            throw new InvalidOperationException("Unexpected history layout");
        var lib = NativeLibrary.Load(Environment.GetEnvironmentVariable("PVS_CORE_LIB")!);
        _benchLinear = (delegate* unmanaged[Cdecl]<ulong,uint,ulong,uint,uint,int>)NativeLibrary.GetExport(lib,"pvs_core_bench_commit_linear");
        _benchFour = (delegate* unmanaged[Cdecl]<ulong,uint,ulong,uint,uint,int>)NativeLibrary.GetExport(lib,"pvs_core_bench_commit_four");
        var rng = new Random(20);
        var count = 0;
        foreach (var size in new[] { 0,1,2,3,4,5,7,8,9,15,16,17,63,64,129,1024,5000,65000 })
        {
            var length = size + 2;
            var indices = new PvsIndex[size];
            var seed = new PvsData[length + 2];
            for (var j = 0; j < seed.Length; j++)
                seed[j] = new PvsData { LastSeen = new((uint)j), LastLeftView = new(7), EntityLastAcked = new(8) };
            for (var i = 0; i < indices.Length; i++)
                indices[i] = new PvsIndex(rng.Next(length));
            var tick = GameTick.MaxValue;
            var expected = (PvsData[])seed.Clone();
            foreach (var index in indices)
                expected[index.Index+1].LastSeen = tick;
            for (var mode = 0; mode < 5; mode++)
            {
                var data = (PvsData[])seed.Clone();
                MarkForBench(mode, data.AsSpan(1,length),indices,tick);
                if (!MemoryMarshal.AsBytes(data.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(expected.AsSpan())))
                    throw new InvalidOperationException("Wrong history or modified ACK");
                count++;
                foreach (var invalid in new[]{-1,length})
                {
                    var bad = new[] { new PvsIndex(invalid) };
                    try
                    {
                        MarkForBench(mode, data.AsSpan(1,length),bad,tick);
                        throw new InvalidOperationException("No bounds check");
                    }
                    catch (IndexOutOfRangeException) { }
                    if (!MemoryMarshal.AsBytes(data.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(expected.AsSpan())))
                        throw new InvalidOperationException("Damaged history");
                    count++;
                }
            }
        }
        System.Console.WriteLine($"CommitProof {count} marker checks incl. guard bytes, stale ACK and invalid slots");
    }
'''
def replace(source,old,new):
    assert old in source, old
    return source.replace(old,new,1)
s=replace(s,'    private bool SerializeStatesNative()',helpers+'\n    private bool SerializeStatesNative()')
s=replace(s,'''            committing = true;
            var curTick = _gameTiming.CurTick;
            foreach (var session in sessions)''','''            committing = true;
            var cpu = CommitClock();
            var wall = System.Diagnostics.Stopwatch.GetTimestamp();
            var curTick = _gameTiming.CurTick;
            if (_benchCommit == 5) ParallelMark(sessions, curTick);
            foreach (var session in sessions)''')
s=replace(s,'''                foreach (var index in visible)
                    history[index.Index].LastSeen = curTick;''','''                if (_benchCommit != 5) MarkForBench(_benchCommit, history, visible, curTick);
                if (_benchAudit)
                {
                    foreach (var index in visible)
                        if (history[index.Index].LastSeen != curTick)
                            throw new InvalidOperationException("Missed visibility");
                }''')
s=replace(s,'''            _nativeCutoverTicks++;''','''            _benchCommitTimes[0] += System.Diagnostics.Stopwatch.GetTimestamp() - wall;
            _benchCommitTimes[1] += CommitClock() - cpu;
            _benchCommitTimes[2]++;
            _nativeCutoverTicks++;''')
src.write_text(s)
