# SPDX-License-Identifier: MIT
from pathlib import Path
import sys
root=Path(sys.argv[1])
p=root/'Robust.Shared/GameObjects/EntitySystemManager.cs'
s=p.read_text()
start='                    using (_profManager.Value(updReg.ProfileName))'
assert s.count(start)==2
s=s.replace(start, '                    RunnerProbe.Last = updReg.ProfileName; var startSample = RunnerProbe.Active ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;\n'+start, 1)
end='                        updReg.System.Update(frameTime);\n                    }'
assert s.count(end)==1
s=s.replace(end,end+'\n                    if (startSample != 0L) RunnerProbe.Add(updReg.ProfileName, startSample);')
p.write_text(s)
p=root/'Robust.Server/BaseServer.cs'
s=p.read_text()
start='            ServerCurTick.Set(_time.CurTick.Value);'
assert s.count(start)==1
s=s.replace(start,'''            var runner = Robust.Shared.GameObjects.RunnerProbe.Active;
            var before = runner ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
            if (runner)
            {
                Robust.Shared.GameObjects.RunnerProbe.Last = "movement"; Robust.Shared.GameObjects.RunnerProbe.Move!();
                Robust.Shared.GameObjects.RunnerProbe.Add("Prepare", before);
            }
'''+start)
end='                _stateManager.SendGameStateUpdate();'
assert s.count(end)==1
s=s.replace(end,'''                Robust.Shared.GameObjects.RunnerProbe.Last = "pvs"; var beforePvs = runner ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
'''+end+'''
                if (runner)
                {
                    Robust.Shared.GameObjects.RunnerProbe.Add("GameStates", beforePvs);
                    Robust.Shared.GameObjects.RunnerProbe.Times.Add(System.Diagnostics.Stopwatch.GetTimestamp() - before);
                    Robust.Shared.GameObjects.RunnerProbe.After!();
                }''')
p.write_text(s)
(root/'Robust.Shared/GameObjects/RunnerProbe.cs').write_text('''using System;
using System.Collections.Generic;
namespace Robust.Shared.GameObjects;
public static class RunnerProbe
{
    public static bool Active;
    public static Action? Move;
    public static Action? After;
    public static string Last = "init";
    public static readonly List<long> Times = new(1000);
    public static readonly Dictionary<string, long> Stages = new();
    public static void Add(string name, long stamp)
    {
        var elapsed = System.Diagnostics.Stopwatch.GetTimestamp() - stamp;
        Stages.TryGetValue(name, out var was);
        Stages[name] = was + elapsed;
    }
}
''')
