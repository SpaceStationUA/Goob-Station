# SPDX-License-Identifier: AGPL-3.0-or-later
"""Runner-only A/B. Keep the candidate by default for the integration fixture."""
from pathlib import Path
import subprocess
import sys
p = Path(sys.argv[1])
old = subprocess.check_output(['git', '-C', 'RobustToolbox', 'show', 'HEAD:Robust.Server/GameStates/PvsSystem.NativeCutover.cs'], text=True)
new = p.read_text()
def parts(source):
    begin = source.index('    private unsafe bool ParseNativeDirectOutput(')
    end = source.index('    private void ResetNativeTaskKeyMap()', begin)
    return source[:begin], source[begin:end], source[end:]
head, baseline, tail = parts(old)
left, candidate, right = parts(new)
assert head == left and tail == right and baseline != candidate
p.write_text(head + '''
    private int _benchReader = 1;
    private bool ParseNativeDirectOutput(byte[] outBuf, long written, int first, int count)
    {
        return _benchReader == 0 ? ParsePairA(outBuf, written, first, count) : ParsePairB(outBuf, written, first, count);
    }

''' + baseline.replace('ParseNativeDirectOutput(', 'ParsePairA(') + candidate.replace('ParseNativeDirectOutput(', 'ParsePairB(') + tail)
