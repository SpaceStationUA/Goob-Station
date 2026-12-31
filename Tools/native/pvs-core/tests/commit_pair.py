# SPDX-License-Identifier: AGPL-3.0-or-later
"""Instrument the runner only. Every marker is invoked after all finalizers have succeeded."""
from pathlib import Path
import sys

src = Path(sys.argv[1])
s = src.read_text()
helpers = '''
    private int _benchCommit = 0;
    private bool _benchAudit = false;
    private readonly long[] _benchCommitTimes = new long[3];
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

'''
# A is the original bounds-checked mark. C repeats the earlier 16-ahead measurement.
candidates = [(8,1),(16,1),(32,1),(64,1),(32,2),(64,2),(64,4)]
for distance,step in candidates:
    marker = f'''
    private static unsafe void Ahead{distance}Step{step}(Span<PvsData> history, Span<PvsIndex> visible, GameTick tick)
    {{
        var i = 0;
        if (System.Runtime.Intrinsics.X86.Sse.IsSupported{'' if distance == 16 else ' && visible.Length >= 512'})
        {{
            fixed (PvsData* start = history)
            {{
                for (; i < visible.Length - {distance}; i += {step})
                {{
                    var ahead = visible[i + {distance}].Index;
                    if ((uint)ahead < (uint)history.Length)
                        System.Runtime.Intrinsics.X86.Sse.Prefetch0(start + ahead);
'''
    for lane in range(step):
        marker += f'                    history[visible[i + {lane}].Index].LastSeen = tick;\n'
    helpers+=marker+'''                }
            }
        }
        for (; i < visible.Length; i++)
            history[visible[i].Index].LastSeen = tick;
    }
'''
helpers+='''
    private static void MarkForBench(int mode, Span<PvsData> history, Span<PvsIndex> visible, GameTick tick)
    {
        switch (mode)
        {
            case 0: Linear(history, visible, tick); return;
'''
for mode,(distance,step) in enumerate(candidates,1):
    helpers+=f'            case {mode}: Ahead{distance}Step{step}(history, visible, tick); return;\n'
helpers+='''
            default: throw new InvalidOperationException();
        }
    }

    private unsafe void BenchProveCommit()
    {
        if (Unsafe.SizeOf<PvsData>() != 16 || Unsafe.SizeOf<PvsIndex>() != 4 ||
            Marshal.OffsetOf<PvsData>(nameof(PvsData.LastSeen)) != IntPtr.Zero)
            throw new InvalidOperationException("Unexpected history layout");
        if (!System.Runtime.Intrinsics.X86.Sse.IsSupported)
            throw new InvalidOperationException("Need x86 prefetch");
        var rng = new Random(20);
        var count = 0;
        foreach (var size in new[] { 0,1,2,3,4,5,7,8,9,15,16,17,63,64,65,129,511,512,513,1024,5000,65000 })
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
            for (var mode = 0; mode < 8; mode++)
            {
                var data = (PvsData[])seed.Clone();
                MarkForBench(mode, data.AsSpan(1,length),indices,tick);
                if (!MemoryMarshal.AsBytes(data.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(expected.AsSpan())))
                    throw new InvalidOperationException("Wrong history or modified ACK");
                count++;
                foreach (var invalid in new[]{-1,length})
                {
                    foreach (var at in new[] {0,8,16,32,64,65,511})
                    {
                        var bad = new PvsIndex[521];
                        Array.Fill(bad, new PvsIndex(0));
                        bad[at] = new PvsIndex(invalid);
                        var trial = (PvsData[])data.Clone();
                        var target = (PvsData[])data.Clone();
                        if (at != 0)
                            target[1].LastSeen = tick;
                        try
                        {
                            MarkForBench(mode, trial.AsSpan(1,length),bad,tick);
                            throw new InvalidOperationException("No bounds check");
                        }
                        catch (IndexOutOfRangeException) { }
                        if (!MemoryMarshal.AsBytes(trial.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(target.AsSpan())))
                            throw new InvalidOperationException("Damaged history");
                        count++;
                    }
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
            foreach (var session in sessions)''')
s=replace(s,'''                foreach (var index in visible)
                    history[index.Index].LastSeen = curTick;''','''                MarkForBench(_benchCommit, history, visible, curTick);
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
