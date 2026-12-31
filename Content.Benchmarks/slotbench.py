# SPDX-License-Identifier: MIT
import subprocess
from pathlib import Path
src='Robust.Server/GameStates/PvsSystem.NativeCutover.cs'
p=Path('RobustToolbox')/src
s=p.read_text()
prior=subprocess.check_output(['git','-C','RobustToolbox','show','HEAD:'+src],text=True)
fields=prior[prior.index('    private ulong[] _nativeTaskKeyKeys'):prior.index('    private int _nativeCutoverTicks;')]
old=prior[prior.index('    private void ResetNativeTaskKeyMap'):prior.index('    private unsafe bool NativePlanStatesDirect')]
data=fields+old
for name in ['_nativeTaskKeyGen','_nativeTaskKeyCount','GrowNativeTaskKeyMap','ResetNativeTaskKeyMap']:
    data=data.replace(name,name+"Baseline")
s=s.replace('    private int _nativeTaskKeyGen;',data+'''    internal static int LastSeenMode = 0;
    internal static long[] Timers = new long[6];

    private int _nativeTaskKeyGen;''')
start='            _nativeTaskCount = 0;\n            ResetNativeTaskKeyMap();'
assert s.count(start)==1
s=s.replace(start,'''            var startTasks = System.Diagnostics.Stopwatch.GetTimestamp();
            var slots = (LastSeenMode & 1) != 0;
            _nativeTaskCount = 0;
            if (slots)
                ResetNativeTaskKeyMap();
            if (!slots || LastSeenMode == 7)
                ResetNativeTaskKeyMapBaseline();''')
# The exact same hot path and identical session input, switch only the key resolution.
a=s.index('                    var slot = FindNativeTaskSlot(key);')
b=s.index('                    if (!TryGetNativeIndexEntity',a)
s=s[:a]+'''                    int slot = 0;
                    if (slots)
                    {
                        slot = FindNativeTaskSlot(key);
                        if (LastSeenMode == 7)
                        {
                            var found = TryGetNativeTaskKey(key, out var id);
                            if (found != (_nativeTaskSlots[slot].Generation == _nativeTaskKeyGen) ||
                                found && id != _nativeTaskSlots[slot].TaskId)
                                throw new InvalidOperationException("Different task id");
                        }
                        if (_nativeTaskSlots[slot].Generation == _nativeTaskKeyGen)
                        {
                            taskIds[ei] = _nativeTaskSlots[slot].TaskId;
                            sharedHits++;
                            continue;
                        }
                    }
                    else if (TryGetNativeTaskKey(key, out var existing))
                    {
                        taskIds[ei] = existing;
                        sharedHits++;
                        continue;
                    }

'''+s[b:]
a=s.index('                        _nativeTaskSlots[slot] = new NativeTaskSlot')
b=s.index('                        sharedBuilds++;',a)
s=s[:a]+'''                        if (slots)
                        {
'''+''.join('    '+l for l in s[a:b].splitlines(keepends=True))+'''                        }
                        if (!slots || LastSeenMode == 7)
                        {
                            AddNativeTaskKey(key, taskId);
                        }
'''+s[b:]
marker='            var taskCount = _nativeTaskCount;'
assert s.count(marker)==1
s=s.replace(marker,marker+'''
            Timers[0] += System.Diagnostics.Stopwatch.GetTimestamp() - startTasks;
            Timers[1] += taskCount;
            Timers[2] += sharedHits;
            Timers[3] += nonShareBuilds;
            Timers[4] += stateEntries;''')
marker='        ref var pvsMeta = ref _metadataMemory.GetRef(index);'
assert s.count(marker)==1
s=s.replace(marker,marker+'''
        if ((LastSeenMode & 2) != 0 && (uint)index < (uint)_slotEntities.Length)
        {
            ref var ent = ref _slotEntities[index];
            if (ent.Comp is { } cached && cached.PvsData.Index == index && cached.NetEntity == pvsMeta.NetEntity && !cached.EntityDeleted)
            {
                if (LastSeenMode == 7)
                {
                    if (!EntityManager.TryGetEntityData(pvsMeta.NetEntity, out var u, out var m) ||
                        ent.Owner != u.Value || !ReferenceEquals(m, cached))
                        throw new InvalidOperationException("Slot disagrees with live entity");
                }
                uid = ent.Owner;
                meta = cached;
                return true;
            }
            Timers[5]++;
        }''')
p.write_text(s)
p=p.with_name("PvsSystem.DataStorage.cs")
s=p.read_text()
s=s.replace('    private void OnEntityAdded(Entity<MetaDataComponent> entity)', '''    private Entity<MetaDataComponent>[] _slotEntities = Array.Empty<Entity<MetaDataComponent>>();
    private void OnEntityAdded(Entity<MetaDataComponent> entity)''')
s=s.replace('        AssignEntityPointer(entity.Comp);','''        AssignEntityPointer(entity.Comp);
        var index = entity.Comp.PvsData.Index;
        if (index >= _slotEntities.Length)
            Array.Resize(ref _slotEntities, _metadataMemory.CurrentSize);
        _slotEntities[index] = entity;''')
s=s.replace('        _incomingReturns.Add(ptr);','''        _slotEntities[ptr.Index] = default;
        _incomingReturns.Add(ptr);''')
s=s.replace('        _metadataMemory.Clear();','''        _slotEntities = Array.Empty<Entity<MetaDataComponent>>();
        _metadataMemory.Clear();''')
p.write_text(s)
