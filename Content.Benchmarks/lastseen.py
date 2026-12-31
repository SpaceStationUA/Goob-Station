from pathlib import Path
p=Path('RobustToolbox/Robust.Server/GameStates/PvsSystem.NativeCutover.cs')
s=p.read_text()
key='    private bool SerializeStatesNative()'
assert s.count(key)==1
s=s.replace(key,'''    internal static int LastSeenMode = 0;
    internal static long[] LastProbe = new long[12];

    private static void MarkLast(int field, ref long timestamp)
    {
        var next = System.Diagnostics.Stopwatch.GetTimestamp();
        LastProbe[field] += next - timestamp;
        timestamp = next;
    }

    private void CommitNativeVisibility(int si)
    {
        var session = _sessions[si];
        var curTick = _gameTiming.CurTick;
        var visible = CollectionsMarshal.AsSpan(session.ToSend);
        var history = session.DataMemory.GetSpan();
        foreach (var index in visible)
            history[index.Index].LastSeen = curTick;

        if (session.LastSent is { } last && last.ToTick == curTick &&
            last.PreviouslySent.Count == visible.Length &&
            MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(last.PreviouslySent))
                .SequenceEqual(MemoryMarshal.AsBytes(visible)))
        {
            session.LastSent = null;
        }
        StoreSendHistory(session);
        session.ClearState();
    }

'''+key)
s=s.replace('            // Phase 1:', '            var last = System.Diagnostics.Stopwatch.GetTimestamp();\n            // Phase 1:'.replace('var last =','var marker ='))
for n,marker in enumerate(['            PrepareNativeDirectPacks(sessions, parallelSessions);','            if (!NativePlanStatesDirect(sessions, parallelSessions, opts))', '            // Phase 2:', '            var taskCount = _nativeTaskCount;', '            // Phase 3:', '            // Phase 4:']):
    assert s.count(marker)==1,marker
    s=s.replace(marker,'            MarkLast('+str(n)+', ref marker);\n'+marker)
pos=s.index('            var curTick = _gameTiming.CurTick;',s.index('            committing = true;'))
end=s.index('            _nativeCutoverTicks++;',pos)
s=s[:pos]+'''            if (LastSeenMode != 0 && parallelSessions)
                Parallel.For(0, sessions.Length, opts, CommitNativeVisibility);
            else
            {
'''+''.join('    '+line if line.strip() else line for line in s[pos:end].splitlines(keepends=True))+'''            }
            MarkLast(6, ref marker);
            LastProbe[8] += taskCount;
            LastProbe[9] += stateEntries;
            LastProbe[10] += sharedHits;
            LastProbe[11] += _nativeChunkContentsCount;
'''+s[end:]
s=s.replace('            ClearNativeReferences();','            var cleanStart = System.Diagnostics.Stopwatch.GetTimestamp();\n            ClearNativeReferences();\n            MarkLast(7, ref cleanStart);')
p.write_text(s)
