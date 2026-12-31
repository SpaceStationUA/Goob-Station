from pathlib import Path
r=Path('RobustToolbox/Robust.Server/GameStates')
sig='delegate* unmanaged[Cdecl]<ulong, ulong, uint, uint, uint, uint, ulong, uint, ulong, uint, ulong, int>'
n=r/'PvsSystem.Native.cs'
s=n.read_text().replace('            _nativeAvailable = true;', '            _probeGuard = ('+sig+')NativeLibrary.GetExport(handle, "pvs_core_guard");\n            _nativeAvailable = true;',1)
n.write_text(s)
p=r/'PvsSystem.NativeCutover.cs'
s=p.read_text()
point=s.index('    private unsafe bool ParseNativeDirectOutput(')
a=s.index('            var stateIndex = 0;',point)
b=s.index('            // Pirate: PvsIndex wraps',a)
old=s[a:b]
guard_pre=old[old.index('            for (var ii'):old.index('                // Pirate: a missing entry')]
common='''(Span<int> indices, Span<NativePlanState> states, int slots,
        PvsMetadata* metaBase, PvsData* dataBase, GameTick curTick, GameTick fromTick, bool requestedFull, ulong[] seen)'''
new_fields='''    private unsafe '''+sig+''' _probeGuard;
    public int ProbeGuardMode = 0;
    public long ProbeGuardTime;
    public long ProbeGuardItems;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static unsafe bool ProbeLegacy'''+common+'''
    {
        var stateCount = states.Length;
'''+old+'''        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static unsafe bool ProbeFast'''+common+'''
    {
        var previous = curTick - 1;
        var canStay = previous != GameTick.Zero && fromTick != GameTick.Zero;
        var stateIndex = 0;
'''+guard_pre+'''                ref var data = ref dataBase[index];
                ref var metadata = ref metaBase[index];
                if (data.LastSeen == curTick || metadata.LifeStage >= EntityLifeStage.Terminating)
                    return false;

                var expectedAction = 2;
                var expectedBase = data.EntityLastAcked.Value;
                if (requestedFull)
                {
                    expectedAction = 1;
                    expectedBase = 0;
                }
                else if (canStay & (data.LastSeen == previous) & (data.EntityLastAcked >= fromTick) & (data.LastLeftView < fromTick))
                {
                    if (metadata.LastModifiedTick <= fromTick)
                        continue;
                    expectedAction = 3;
                    expectedBase = fromTick.Value;
                }

                if ((uint)stateIndex >= (uint)states.Length)
                    return false;
                var entry = states[stateIndex++];
                if (entry.Index != index || entry.Action != expectedAction || entry.BaseTick != expectedBase)
                    return false;
            }
        return stateIndex == states.Length;
    }

    private static bool Unique(Span<int> indices, int slots, ulong[] seen)
    {
'''+guard_pre+'''            }
        return true;
    }

'''
audit='''            var mode = ProbeGuardMode;
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            if (mode == 0)
            {
                if (!ProbeLegacy(indices, states, slots, metaBase, dataBase, curTick, fromTick, requestedFull, seen))
                    return false;
            }
            else if (mode == 1)
            {
                if (!ProbeFast(indices, states, slots, metaBase, dataBase, curTick, fromTick, requestedFull, seen))
                    return false;
            }
            else
            {
                if (mode == 3 && !Unique(indices, slots, seen))
                    return false;
                fixed (int* ids = indices)
                fixed (ulong* wordsPtr = seen)
                fixed (NativePlanState* records = states)
                {
                    if (_probeGuard((ulong) metaBase, (ulong) dataBase, (uint)slots, curTick.Value, fromTick.Value, requestedFull ? 1u : 0u,
                            (ulong) ids, (uint)indices.Length, (ulong) records, (uint)states.Length, mode == 3 ? 0UL : (ulong) wordsPtr) != 1)
                        return false;
                }
            }
            Interlocked.Add(ref ProbeGuardTime, System.Diagnostics.Stopwatch.GetTimestamp() - start);
            Interlocked.Add(ref ProbeGuardItems, indices.Length);

'''
s=s[:point]+new_fields+s[point:a]+audit+s[b:]
p.write_text(s)
