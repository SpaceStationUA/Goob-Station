from pathlib import Path
from subprocess import run
root=Path('RobustToolbox')
shared=root/'Robust.Shared'
tree=shared/'Physics/B2DynamicTree.cs'
islands=shared/'Physics/Systems/SharedPhysicsSystem.Island.cs'
old=tree.read_text()
run(['git','-C',root,'apply','--unidiff-zero',Path(__file__).resolve().with_suffix('.patch')],check=True)
new=tree.read_text()
def body(text,name):
    start=text.index('        private void '+name+'(')
    end=text.index('\n        }',start)+10
    return text[start:end]
helper='''
        private sealed class PirateTrace
        {
            public readonly HashSet<Robust.Shared.GameObjects.EntityUid> Ids = new();
            public readonly HashSet<Proxy> Leaves = new();
            public long Count, Steps, Visited;
            public int Max;
        }

        private PirateTrace? _pirateTrace;
        public string PiratePath(string name)
        {
            var trace=_pirateTrace ?? new PirateTrace();
            _pirateTrace=null;
            return $"{name}={ProxyCount}/{Height}/{trace.Count}/{trace.Ids.Count}/{trace.Leaves.Count}/{trace.Steps}/{trace.Visited}/{trace.Max}";
        }
        private void PirateStart(Proxy leaf)
        {
            var t=_pirateTrace ??=new PirateTrace();
            t.Count++;
            t.Leaves.Add(leaf);
            if(_nodes[leaf].UserData is Robust.Shared.GameObjects.EntityUid uid)
                t.Ids.Add(uid);
            if(_nodes[leaf].UserData is Robust.Shared.Physics.Dynamics.FixtureProxy fixture)
                t.Ids.Add(fixture.Entity);
            var d=0;
            for(var i=_nodes[leaf].Parent;i!=Proxy.Free;i=_nodes[i].Parent)
                d++;
            t.Max=Math.Max(t.Max,d);
            t.Steps+=Math.Max(d-1,0);
        }

        public bool PirateRotateBelowRoot()
        {
            for(var i=0;i<_nodes.Length;i++)
            {
                if(_nodes[i].Height<2 || _nodes[i].Parent==Proxy.Free) continue;
                RotateNodes((Proxy)i);
                return true;
            }
            return false;
        }

        private void PirateSame(B2DynamicTree<T> b)
        {
            if(_root!=b._root || _freeList!=b._freeList || NodeCount!=b.NodeCount ||
               ProxyCount!=b.ProxyCount || MutationVersion!=b.MutationVersion || _nodes.Length!=b._nodes.Length)
                throw new Exception("Tree header mismatch");
            for(var i=0;i<_nodes.Length;i++)
            {
                ref var n = ref _nodes[i];
                ref var m = ref b._nodes[i];
                if(n.Height!=m.Height || n.Parent!=m.Parent || n.Child1!=m.Child1 || n.Child2!=m.Child2 ||
                   n.CategoryBits!=m.CategoryBits || n.Next!=m.Next || n.QueryEnlarged!=m.QueryEnlarged ||
                   n.Enlarged!=m.Enlarged || !EqualityComparer<T>.Default.Equals(n.UserData,m.UserData) ||
                   !Vector128.EqualsAll(n.Aabb.AsVector4.AsVector128().AsInt32(),m.Aabb.AsVector4.AsVector128().AsInt32()))
                    throw new Exception($"Tree node mismatch {typeof(T)} probe={PirateFrame.Probes} i={i} h={n.Height}/{m.Height} bounds={n.Aabb}/{m.Aabb}");
            }
            PirateFrame.Hits++;
        }
'''
new=new.replace('        public int ProxyCount;','        public int ProxyCount;'+helper)
for method,args in [('RemoveLeaf','leaf'),('InsertLeaf','leaf, shouldRotate')]:
    control=body(old,method).replace("RotateNodes(index);","RotateNodesInternal(index);")
    candidate=body(new,method)
    assert control.endswith('}') and candidate.endswith('}')
    if control==candidate: continue
    s=control[:control.index('{')]+'''{
            if (PirateFrame.Verify && (++PirateFrame.Probes % PirateFrame.Every==0))
            {
                var other=(B2DynamicTree<T>)MemberwiseClone();
                other._nodes=(Node[])_nodes.Clone();
                other.ReferenceMETHOD(ARGS);
                CandidateMETHOD(ARGS);
                PirateSame(other);
                return;
            }

            if(PirateFrame.Candidate)
                CandidateMETHOD(ARGS);
            else
                ReferenceMETHOD(ARGS);
        }

'''.replace('METHOD',method).replace('ARGS',args)
    instrumented=candidate
    if method=='RemoveLeaf':
        instrumented=candidate.replace('var nodes = _nodes;','PirateStart(leaf);\n            var nodes = _nodes;',1).replace('ref var node = ref nodes[index];','_pirateTrace!.Visited++;\n                    ref var node = ref nodes[index];',1)
        instrumented=instrumented.replace('void RemoveLeaf(','void DiagnosticRemoveLeaf(')
        s=s.replace('CandidateRemoveLeaf(leaf);\n                PirateSame(other);','DiagnosticRemoveLeaf(leaf);\n                PirateSame(other);')
        s=s.replace('if(PirateFrame.Candidate)','if(PirateFrame.Verify) DiagnosticRemoveLeaf(leaf);\n            else if(PirateFrame.Candidate)')
        s+=instrumented+'\n\n'
    new=new.replace(candidate,s+control.replace('void '+method+'(','void Reference'+method+'(')+'\n\n'+candidate.replace('void '+method+'(','void Candidate'+method+'('))
tree.write_text(new)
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
