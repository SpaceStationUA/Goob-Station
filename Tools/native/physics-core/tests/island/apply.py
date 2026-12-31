from pathlib import Path
root = Path('RobustToolbox')
shared = root/'Robust.Shared'
game = shared/'GameObjects/Systems'
physics = shared/'Physics/Systems'
engine = root/'Robust.Server'
def edit(path, changes):
    src=path.read_text()
    for text, replacement in changes:
        assert src.count(text)==1, (path,text,src.count(text))
        src=src.replace(text,replacement)
    path.write_text(src)
profile="global::Robust.Shared.Physics.Systems.PirateFrame"
def wrap(text, slot):
    return (text,'using ('+profile+'.Watch('+str(slot)+'))\n'+text)
def scope(text, slot, name='scopeProbe'):
    return (text,text+'\nusing var '+name+' = '+profile+'.Watch('+str(slot)+');')
def startScope(path, text, slot):
    src=path.read_text()
    start=src.index(text)
    end=src.index('{',start)+1
    edit(path,[scope(src[start:end],slot)])
(physics/'PirateFrame.cs').write_text('''
namespace Robust.Shared.Physics.Systems;
public static class PirateFrame
{
    [System.ThreadStatic] public static bool Enabled;
    public static long[] Time = new long[31];
    public static long[] Hits = new long[31];
    public static int TreeHeight;
    public static Sample Watch(int slot)
    {
        return Enabled ? new Sample(slot,System.Diagnostics.Stopwatch.GetTimestamp()) : default;
    }
    public readonly struct Sample(int slot,long stamp) : System.IDisposable
    {
        public void Dispose()
        {
            if (stamp==0) return;
            Time[slot] += System.Diagnostics.Stopwatch.GetTimestamp()-stamp;
            Hits[slot]++;
        }
    }
}
''')
island=physics/'SharedPhysicsSystem.Island.cs'
edit(island,[
    ('        // Update data sequentially','        using var postScope = PirateFrame.Watch(0);\n        // Update data sequentially'),
    wrap('UpdateBodies(in island, solvedPositions, solvedAngles, linearVelocities, angularVelocities);',1),
    wrap('SleepBodies(in island, sleepStatus);',2),
    wrap('physicsDirtied |= SetLinearVelocity(uid, linVelocity, false, wakeBody: !body.Awake, body: body);',3),
    wrap('physicsDirtied |= SetAngularVelocity(uid, angVelocity, false, body: body);',4),
    wrap('_transform.SetLocalPositionRotation(uid,\n                    xform.LocalPosition + position,',5),
    wrap('                Dirty(uid, body);',6)])
transform=game/'SharedTransformSystem.Component.cs'
edit(transform,[
    wrap('DirtyFields(uid, xform, meta, PosRotDirtyFields);\n        xform.MatricesDirty',7),
    wrap('RaiseMoveEvent(\n            (uid, xform, meta),\n            oldParent,\n            oldPosition,\n            oldRotation,\n            xform.MapUid,\n            checkTraversal: !oldPosition.Equals(pos));',8)])
event=game/'SharedTransformSystem.cs'
edit(event,[
    wrap('OnBeforeMoveEvent?.Invoke(ref ev);\n            }',9),
    wrap('RaiseLocalEvent(ev.Sender, ref ev);',10),
    wrap('OnGlobalMoveEvent?.Invoke(ref ev);',11),
    wrap('_traversal.CheckTraverse(ent);',12)])
lookup=game/'EntityLookupSystem.cs'
startScope(lookup,'private void OnMove(ref MoveEvent args)',13)
startScope(engine/'GameStates/PvsSystem.Entity.cs','private void OnEntityMove(ref MoveEvent ev)',14)
startScope(lookup,'private void AddOrMoveProxies(',15)
edit(lookup,[wrap('tree.MoveProxy(proxy.ProxyId, bounds);',16)])
tree=shared/'Physics/B2DynamicTree.cs'
startScope(tree,'private void RemoveLeaf(Proxy leaf)',17)
startScope(tree,'private void InsertLeaf(Proxy leaf, bool shouldRotate)',18)
startScope(tree,'public Proxy FindBestSibling(Box2 boxD)',19)
edit(tree,[('            InsertLeaf(proxy, shouldRotate);','            InsertLeaf(proxy, shouldRotate);\n            if ('+profile+'.Enabled) '+profile+'.TreeHeight=System.Math.Max('+profile+'.TreeHeight, Height);')])
startScope(engine/'GameStates/PvsSystem.Dirty.cs','private void OnEntityDirty(Entity<MetaDataComponent> uid)',20)
startScope(shared/'GameObjects/EntityManager.cs','public virtual void DirtyEntity(EntityUid uid, MetaDataComponent? metadata = null)',21)
