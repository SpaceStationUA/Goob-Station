# SPDX-License-Identifier: AGPL-3.0-or-later
"""Generate runner-only copies of the pinned parser. The original is always A."""
import sys
from pathlib import Path

p = Path(sys.argv[1])
s = p.read_text()
begin = s.index('    private unsafe bool ParseNativeDirectOutput(')
end = s.index('    private void ResetNativeTaskKeyMap()', begin)
parser = s[begin:end]
startcheck = parser.index('            var stateIndex = 0;')
endcheck = parser.index('            // Pirate: PvsIndex wraps', startcheck)
checks = parser[startcheck:endcheck]
body = checks.index('                if (data.LastSeen == curTick')
prefix = checks[:body]
suffix = '''
                if (stateIndex >= states.Length)
                    return false;

                var entry = states[stateIndex++];
                if (entry.Index != index || entry.Action != expectedAction || entry.BaseTick != expectedBase)
                    return false;
            }

            if (stateIndex != stateCount)
                return false;

'''

def fast(style):
    guard = '''            var previousTick = new GameTick(unchecked(curTick.Value - 1u));
            var continuing = !requestedFull && fromTick != GameTick.Zero && previousTick != GameTick.Zero;
'''
    if style in ('B','D'):
        branch = '''                if (metadata.LifeStage >= EntityLifeStage.Terminating)
                    return false;

                uint expectedAction;
                uint expectedBase;
                if (continuing && data.LastSeen == previousTick &&
                    data.EntityLastAcked >= fromTick && data.LastLeftView < fromTick)
                {
                    if (metadata.LastModifiedTick <= fromTick)
                        continue;

                    expectedAction = 3;
                    expectedBase = fromTick.Value;
                }
                else
                {
                    if (data.LastSeen == curTick)
                        return false;

                    expectedAction = requestedFull ? 1u : 2u;
                    expectedBase = requestedFull ? 0u : data.EntityLastAcked.Value;
                }
'''
        if style=='D':
            branch = branch.replace('''continuing && data.LastSeen == previousTick &&
                    data.EntityLastAcked >= fromTick && data.LastLeftView < fromTick''','''continuing & (data.LastSeen == previousTick) &
                    (data.EntityLastAcked >= fromTick) & (data.LastLeftView < fromTick)''')
    else:
        branch = '''                if (data.LastSeen == curTick || metadata.LifeStage >= EntityLifeStage.Terminating)
                    return false;

                uint expectedAction;
                uint expectedBase;
                if (requestedFull)
                {
                    expectedAction = 1;
                    expectedBase = 0;
                }
                else if (!continuing || data.LastSeen != previousTick ||
                         data.EntityLastAcked < fromTick || data.LastLeftView >= fromTick)
                {
                    expectedAction = 2;
                    expectedBase = data.EntityLastAcked.Value;
                }
                else if (metadata.LastModifiedTick > fromTick)
                {
                    expectedAction = 3;
                    expectedBase = fromTick.Value;
                }
                else
                {
                    continue;
                }
'''
    return guard + prefix + branch + suffix

loops = [checks] + [fast(x) for x in 'BCD']
copies = []
for tag, loop in zip('ABCD',loops):
    copies.append(parser.replace(checks,loop).replace('ParseNativeDirectOutput(', 'ParseBench'+tag+'('))
    copies.append('''    private static unsafe bool CheckBench'''+tag+'''(
        int slots, Span<int> indices, Span<NativePlanState> states, ulong[] seen, PvsData* dataBase,
        PvsMetadata* metaBase, GameTick curTick, GameTick fromTick, bool requestedFull)
    {
            Array.Clear(seen);
            var stateCount = states.Length;
''' +loop+ '''            return true;
    }

''')

wrap = '''
    private int _benchReader = 0;
    private readonly long[] _benchStages = new long[13];
    [StructLayout(LayoutKind.Sequential)]
    private struct BenchTime { public long Seconds, Nanos; }

    [DllImport("libc", EntryPoint = "clock_gettime")]
    private static extern int BenchReadClock(int clock, out BenchTime stamp);

    private static long ClockNs(int clock = 2)
    {
        if (BenchReadClock(clock, out var stamp) != 0)
            throw new InvalidOperationException("No CPU clock");
        return stamp.Seconds * 1_000_000_000L + stamp.Nanos;
    }

    private void Stage(int index, ref long stamp)
    {
        var now = ClockNs();
        _benchStages[index] += now - stamp;
        stamp = now;
    }

    private bool ParseNativeDirectOutput(byte[] outBuf, long written, int first, int count)
    {
        var stamp = ClockNs(3);
        var ok = _benchReader switch
        {
            0 => ParseBenchA(outBuf, written, first, count),
            1 => ParseBenchB(outBuf, written, first, count),
            2 => ParseBenchC(outBuf, written, first, count),
            3 => ParseBenchD(outBuf, written, first, count),
            _ => throw new InvalidOperationException("Unknown variant"),
        };
        Interlocked.Add(ref _benchStages[8], ClockNs(3) - stamp);
        return ok;
    }

    private static unsafe void BenchVerify(int slots, Span<int> ids, Span<NativePlanState> states, ulong[] seen,
        PvsData* hist, PvsMetadata* meta, GameTick now, GameTick from, bool full, bool accept)
    {
        if (CheckBenchA(slots,ids,states,seen,hist,meta,now,from,full) != accept ||
            CheckBenchB(slots,ids,states,seen,hist,meta,now,from,full) != accept ||
            CheckBenchC(slots,ids,states,seen,hist,meta,now,from,full) != accept ||
            CheckBenchD(slots,ids,states,seen,hist,meta,now,from,full) != accept)
            throw new InvalidOperationException($"Plan check mismatch: {now} {from} full={full} {accept}");
    }

    private unsafe void BenchProve()
    {
        const int n = 130;
        PvsData* hist = stackalloc PvsData[n];
        PvsMetadata* meta = stackalloc PvsMetadata[n];
        Span<int> ids = stackalloc int[n];
        Span<int> triples = stackalloc int[n * 3];
        var seen = new ulong[(n + 63) / 64];
        var rng = new Random(1923);
        var clocks = new[] { 0u, 1u, 2u, 98u, 99u, 100u, 0x7fffffffu, uint.MaxValue };
        var tests = 0;
        for (var trial = 0; trial < 2048; trial++)
        {
            var full = trial % 3 == 1;
            var cur = clocks[trial % clocks.Length];
            var from = clocks[(trial / clocks.Length) % clocks.Length];
            var tick = new GameTick(cur);
            var since = new GameTick(from);
            var at = 0;
            for (var i = 0; i < n; i++)
            {
                ids[i] = i;
                var prev = unchecked(cur - 1);
                var last = i % 3 == 0 ? clocks[rng.Next(clocks.Length)] : prev;
                if (last == cur) last = prev;
                var left = i % 5 == 0 ? clocks[rng.Next(clocks.Length)] : 0u;
                var ack = i % 4 == 0 ? clocks[rng.Next(clocks.Length)] : from;
                var dirty = i % 7 == 0 ? clocks[rng.Next(clocks.Length)] : from;
                hist[i] = new PvsData { LastSeen = new(last), LastLeftView = new(left), EntityLastAcked = new(ack) };
                meta[i] = new PvsMetadata { LastModifiedTick = new(dirty), LifeStage = EntityLifeStage.MapInitialized, IsChunkEntity = i % 2 == 0 };
                var entered = from == 0 || last == 0 || last != prev || ack == 0 || ack < from || left >= from;
                if (!full && !entered && dirty <= from) continue;
                triples[at++] = i;
                triples[at++] = full ? 1 : entered ? 2 : 3;
                triples[at++] = full ? 0 : unchecked((int)(entered ? ack : from));
            }
            var states = MemoryMarshal.Cast<int, NativePlanState>(triples[..at]);
            BenchVerify(n, ids, states, seen, hist, meta, tick, since, full, true);
            BenchVerify(n, ids, states[..^1], seen, hist, meta, tick, since, full, false);
            var target = trial % at;
            triples[target] ^= 1;
            BenchVerify(n, ids, states, seen, hist, meta, tick, since, full, false);
            triples[target] ^= 1;
            ids[n-1] = trial % 2 == 0 ? 0 : -1;
            BenchVerify(n, ids, states, seen, hist, meta, tick, since, full, false);
            ids[n-1] = n-1;
            hist[3].LastSeen = tick;
            BenchVerify(n, ids, states, seen, hist, meta, tick, since, full, false);
            hist[3].LastSeen = new GameTick(unchecked(cur - 1));
            meta[1].LifeStage = EntityLifeStage.Terminating;
            BenchVerify(n, ids, states, seen, hist, meta, tick, since, full, false);
            tests += 6;
        }
        System.Console.WriteLine($"ReaderProof {tests} cases across four readers");
    }
'''
# Ensure at least one state exists in every matrix row.
wrap = wrap.replace('var ack = i % 4 == 0 ? clocks[rng.Next(clocks.Length)] : from;',
                    'var ack = i == 0 ? 0u : i % 4 == 0 ? clocks[rng.Next(clocks.Length)] : from;')
s = s[:begin] + wrap + ''.join(copies) + s[end:]
start = s.index('    private bool SerializeStatesNative()')
before, flow = s[:start],s[start:]
for target,add in [
    ('            // Phase 1:', '            var benchStamp = ClockNs();'),
    ('            PrepareNativeDirectPacks(sessions, parallelSessions);', '            Stage(0, ref benchStamp);'),
    ('            if (!NativePlanStatesDirect(sessions, parallelSessions, opts))','            Stage(1, ref benchStamp);'),
    ('            // Phase 2:', '            Stage(2, ref benchStamp);'),
    ('            var taskCount = _nativeTaskCount;', '''            Stage(3, ref benchStamp);
            _benchStages[9] += stateEntries;
            _benchStages[10] += sharedHits;
            _benchStages[11] += sharedBuilds;
            _benchStages[12] += nonShareBuilds;'''),
    ('            // Phase 3:', '            Stage(4, ref benchStamp);'),
    ('            // Phase 4:', '            Stage(5, ref benchStamp);'),
    ('            _nativeCutoverTicks++;', '            Stage(6, ref benchStamp);'),
    ('            ClearNativeReferences();', '            var benchClear = ClockNs();'),
]:
    assert target in flow, target
    flow = flow.replace(target,add+'\n'+target,1)
flow = flow.replace('            ClearNativeReferences();','            ClearNativeReferences();\n            Stage(7, ref benchClear);')
p.write_text(before+flow)
