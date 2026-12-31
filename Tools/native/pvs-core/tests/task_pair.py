# SPDX-License-Identifier: AGPL-3.0-or-later
"""Runner-only benchmark, compare four readers on an identical world."""
from pathlib import Path
import sys
p = Path(sys.argv[1])
s = p.read_text()
gets = p.with_name('PvsSystem.GetStates.cs')
pool = p.with_name('PvsSystem.Pooling.cs')
g = gets.read_text()
g = g.replace('MetaDataComponent meta, bool full = false)', 'MetaDataComponent meta, bool full = false, List<ComponentChange>? owned = null)',1)
g = g.replace('var changed = GetComponentChangeList(meta.NetComponents.Count);','''var changed = owned ?? GetComponentChangeList(meta.NetComponents.Count);
        if (owned != null)
            changed.EnsureCapacity(meta.NetComponents.Count);''',1)
g = g.replace('            _componentChangeListPool.Return(changed);','''            if (owned == null)
                _componentChangeListPool.Return(changed);
            else
                changed.Clear();''',1)
gets.write_text(g)
h = pool.read_text().replace('ReturnEntityState(EntityState state)', 'ReturnEntityState(EntityState state, bool owned = false)')
h = h.replace('            _componentChangeListPool.Return(changes);','''        {
            if (owned)
                changes.Clear();
            else
                _componentChangeListPool.Return(changes);
        }''')
pool.write_text(h)
start = s.index('    private void BuildNativeStateTask(int ti)')
stop = s.index('    private NativeWireWorker AcquireNativeWireWorker()', start)
wire = s.index('    private void BuildNativeStateTaskWithWire(int ti, NativeWireWorker worker)')
head=s[start:s.index('        if (task.Action == 3',start)]
shared=head[head.index('        var state ='):].strip()
owned='''var state = IsPrivate(ti)
            ? BuildEntityState(task.Session, task.Uid, task.Action == 1 ? GameTick.Zero : new GameTick(task.BaseTick),
                task.Meta, task.Action == 1, _nativeLists[ti] ??= new List<ComponentChange>())
            : task.Action == 1
                ? GetFullEntityState(task.Session, task.Uid, task.Meta)
                : GetEntityState(task.Session, task.Uid, new GameTick(task.BaseTick), task.Meta);'''
assert s.count(shared)==2
s=s.replace(shared,owned)
s=s.replace('    private void BuildNativeStateTask(int ti)','''    private readonly List<ComponentChange>?[] _nativeLists = new List<ComponentChange>?[MaxVisPoolSize];
    private bool IsPrivate(int ti) => (_benchReader & 2) != 0 && ti < _nativeLists.Length;

    private void BuildNativeStateTask(int ti)''')
assert s.count('ReturnEntityState(state);')==3
s=s.replace('ReturnEntityState(state);','ReturnEntityState(state, IsPrivate(ti));',2).replace('ReturnEntityState(state);','ReturnEntityState(state, IsPrivate(i));')
first=s.index('                    if (TryGetNativeTaskKey(key, out var existing))')
last=s.index('                    var taskId = _nativeTaskCount;', first)
s=s[:first]+'''                    EntityUid uid;
                    MetaDataComponent meta;
                    var known = TryGetNativeTaskKey(key, out var existing);
                    bool canShare;
                    if (known)
                    {
                        if (existing >= 0)
                        {
                            taskIds[ei] = existing;
                            sharedHits++;
                            continue;
                        }
                        ref readonly var first = ref _nativeTasks[~existing];
                        uid = first.Uid;
                        meta = first.Meta;
                        canShare = false;
                    }
                    else
                    {
                        if (!TryGetNativeIndexEntity(entry.Index, out uid, out meta))
                            throw new InvalidOperationException($"Missing PVS entity at index {entry.Index}.");
                        canShare = CanShareNativeEntityState(uid, meta);
                    }

'''+s[last:]
s=s.replace('                        nonShareBuilds++;','''                        if (!known && (_benchReader & 1) != 0)
                            AddNativeTaskKey(key, ~taskId);
                        nonShareBuilds++;''')
wrap = '''
    private int _benchReader = 3;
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

'''
s = s.replace('    private bool SerializeStatesNative()',wrap+'    private bool SerializeStatesNative()')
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
