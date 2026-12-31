from pathlib import Path
from subprocess import run
root = Path('RobustToolbox')
shared = root/'Robust.Shared'
query = shared/'GameObjects/Systems/SharedMapSystem.Grid.Queries.cs'
islands = shared/'Physics/Systems/SharedPhysicsSystem.Island.cs'
def pointbody(text):
    start=text.index('    public bool TryFindGridAt(EntityUid mapEnt,')
    end=text.index('\n    }',start)+6
    return text[start:end]
base=pointbody(query.read_text())
run(['git','-C',root,'apply','--unidiff-zero',Path(__file__).resolve().with_suffix('.patch')],check=True)
src=query.read_text()
new=pointbody(src)
assert new != base and new.endswith('}') and base.endswith('}')
wrapper=base[:base.index('    {')]+'''    {
        if (PirateFrame.Verify)
        {
            var a = ReferencePoint(mapEnt, worldPos, out var oldId, out var oldComp);
            var b = CandidatePoint(mapEnt, worldPos, out uid, out grid);
            if (a!=b || oldId!=uid || !ReferenceEquals(oldComp,grid))
                throw new InvalidOperationException($"Grid parity: {mapEnt} at {worldPos}, {a}:{oldId} vs {b}:{uid}");
            PirateFrame.Probes++;
            if (b) PirateFrame.Hits++;
            return b;
        }
        return PirateFrame.Candidate
            ? CandidatePoint(mapEnt, worldPos, out uid, out grid)
            : ReferencePoint(mapEnt, worldPos, out uid, out grid);
    }
'''
query.write_text('using Robust.Shared.Physics.Systems;\n'+src.replace(new,wrapper+
                base.replace('public bool TryFindGridAt','private bool ReferencePoint')+'\n\n'+
                new.replace('public bool TryFindGridAt','private bool CandidatePoint')))
(islands.parent/'PirateFrame.cs').write_text('''
namespace Robust.Shared.Physics.Systems;
public static class PirateFrame
{
    public static bool Candidate, Verify;
    public static long Probes, Hits;
    public static long ApplyMain, ApplyWall;
    public static System.Func<long> Clock = static () => 0L;
}
''')
src=islands.read_text()
start='        // Update data sequentially'
end='            SleepBodies(in island, sleepStatus);\n        }'
assert src.count(start)==1 and src.count(end)==1
src=src.replace(start,'''        var mainStamp = PirateFrame.Clock();
        var wallStamp = System.Diagnostics.Stopwatch.GetTimestamp();
'''+start)
src=src.replace(end,end+'''
        PirateFrame.ApplyWall += System.Diagnostics.Stopwatch.GetTimestamp()-wallStamp;
        PirateFrame.ApplyMain += PirateFrame.Clock()-mainStamp;''')
islands.write_text(src)
