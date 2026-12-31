# SPDX-License-Identifier: MIT
from pathlib import Path
p=Path('RobustToolbox/Robust.Server/GameStates/PvsSystem.NativeCutover.cs')
s=p.read_text()
s=s.replace("        ref var cached = ref _nativeIndexEntities[index];", """        if ((RunnerProbe.Mode & 1) == 0)
        {
            if (!EntityManager.TryGetEntityData(pvsMeta.NetEntity, out var lookup, out var lookupMeta))
            {
                uid = default;
                meta = null!;
                return false;
            }
            uid = lookup.Value;
            meta = lookupMeta;
            return true;
        }

        ref var cached = ref _nativeIndexEntities[index];""")
s=s.replace("            uid = cached.Owner;", """            if (RunnerProbe.Mode == 7 &&
                (!EntityManager.TryGetEntityData(pvsMeta.NetEntity, out var check, out var resolvedMeta)
                 || check.Value != cached.Owner || !ReferenceEquals(resolvedMeta, hit)))
                throw new InvalidOperationException("PVS entity identity mismatch");
            uid = cached.Owner;""")
s=s.replace("        cached = (uid, meta);", """        RunnerProbe.Marks[4]++;
        cached = (uid, meta);""")
s=s.replace("            // Phase 2: build the unique states", """            var taskBegin = System.Diagnostics.Stopwatch.GetTimestamp();
            // Phase 2: build the unique states""")
s=s.replace("            var taskCount = _nativeTaskCount;", """            RunnerProbe.Marks[0] += System.Diagnostics.Stopwatch.GetTimestamp() - taskBegin;
            RunnerProbe.Marks[2] += visibleCount;
            RunnerProbe.Marks[3] += _nativeTaskCount;
            RunnerProbe.Marks[6] = _nativeIndexEntities.Length;
            var taskCount = _nativeTaskCount;""")
s=s.replace("            committing = true;", """            var commitStart = System.Diagnostics.Stopwatch.GetTimestamp();
            committing = true;""")
s=s.replace('if (parallelSessions && visibleCount >= 65_536)', 'if ((RunnerProbe.Mode & 2) != 0 && parallelSessions && visibleCount >= 65_536)')
s=s.replace("                _nativeVisibilityJob ??=", "                RunnerProbe.Marks[5]++;\n                _nativeVisibilityJob ??=")
s=s.replace("            _nativeCutoverTicks++;","            RunnerProbe.Marks[1] += System.Diagnostics.Stopwatch.GetTimestamp() - commitStart;\n            _nativeCutoverTicks++;")
p.write_text(s)
