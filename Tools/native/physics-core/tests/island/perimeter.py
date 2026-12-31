from pathlib import Path
from subprocess import run
root=Path('RobustToolbox')
shared=root/'Robust.Shared'
tree=shared/'Physics/B2DynamicTree.cs'
islands=shared/'Physics/Systems/SharedPhysicsSystem.Island.cs'
maths=root/'Robust.Shared.Maths/Box2.cs'
def body(s,start):
    a=s.index(start)
    return s[a:s.index('\n        }',a)+10]
old=body(maths.read_text(),'        public static float UnionPerimeter(')
assert old.endswith('}')
run(['git','-C',root,'apply','--unidiff-zero',Path(__file__).resolve().with_suffix('.patch')],check=True)
src=maths.read_text()
new=body(src,'        public static float UnionPerimeter(')
assert old!=new and new.endswith('}')
maths.write_text(src.replace(new,new+'''

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
'''+old.replace('float UnionPerimeter(','float ReferenceCost(')))
s=tree.read_text()
control=body(s,'        public Proxy FindBestSibling(Box2 boxD)')
assert control.count('Box2.UnionPerimeter(')==3
wrapper='''        public Proxy FindBestSibling(Box2 boxD)
        {
            if (PirateFrame.Verify)
            {
                var a=ReferenceSibling(boxD);
                var b=CheckedSibling(boxD);
                if(a!=b) throw new Exception($"Sibling changed {a} -> {b} bounds={boxD}");
                PirateFrame.Hits++;
                return b;
            }
            return PirateFrame.Candidate ? CandidateSibling(boxD) : ReferenceSibling(boxD);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float CheckCost(in Box2 a, in Box2 b)
        {
            var actual=Box2.UnionPerimeter(a,b);
            var expected=Box2.ReferenceCost(a,b);
            PirateFrame.Probes++;
            if(BitConverter.SingleToInt32Bits(actual)!=BitConverter.SingleToInt32Bits(expected))
                throw new Exception($"Perimeter mismatch actual={BitConverter.SingleToInt32Bits(actual):X8} expected={BitConverter.SingleToInt32Bits(expected):X8} a={a} b={b}");
            return actual;
        }

'''
ref=control.replace('public Proxy FindBestSibling','private Proxy ReferenceSibling').replace('Box2.UnionPerimeter(','Box2.ReferenceCost(')
candidate=control.replace('public Proxy FindBestSibling','private Proxy CandidateSibling')
checks=control.replace('public Proxy FindBestSibling','private Proxy CheckedSibling').replace('Box2.UnionPerimeter(','CheckCost(')
tree.write_text(s.replace(control,wrapper+ref+'\n\n'+candidate+'\n\n'+checks))
(islands.parent/'PirateFrame.cs').write_text('''
namespace Robust.Shared.Physics.Systems;
public static class PirateFrame
{
    public static bool Candidate, Verify;
    public static long Probes, Hits; public static int Every=101;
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
