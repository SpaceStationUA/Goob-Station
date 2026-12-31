# Runner only. Alternate two exact PVS task methods on an identical warmed map.
from pathlib import Path
import subprocess,sys
root=Path(sys.argv[1])
def previous(p):
    return subprocess.check_output(['git','-C',str(root),'show','d953f9ccdd11a59ef8336423e5f4c916d3fecd80:'+str(p.relative_to(root))]).decode()
def method(src,signature):
    a=src.index('    private '+signature)
    b=src.index('\n    }',a)+6
    return src[a:b]
p=root/'Robust.Server/GameStates/PvsSystem.GetStates.cs'
old=previous(p)
s=p.read_text()
b=method(old,'EntityState BuildEntityState(').replace('BuildEntityState(', 'BuildEntityStateOld(').replace('AddChangedComponents(', 'AddChangedComponentsOld(')
c=method(old,'void AddChangedComponents(').replace('AddChangedComponents(', 'AddChangedComponentsOld(')
a=s.index('    private void AddChangedComponents(')
p.write_text(s[:a]+b+'\n\n'+c+'\n\n'+s[a:])
p=p.with_name('PvsSystem.NativeCutover.cs')
old=previous(p)
s=p.read_text()
a=s.index('    private unsafe bool ParseNativeDirectOutput(')
ex='''    private int _benchReader = 1;

    private bool ParseNativeDirectOutput(byte[] outBuf, long written, int first, int count) =>
        _benchReader == 0
          ? ParseOld(outBuf, written, first, count)
          : ParseNew(outBuf, written, first, count);

    private void BuildNativeStateTaskWithWire(int ti, NativeWireWorker worker)
    {
        if (_benchReader == 0)
            BuildOld(ti, worker);
        else
            BuildNew(ti, worker);
    }

    private void ClearNativeReferences()
    {
        if (_benchReader == 0)
            ClearOld();
        else
            ClearNew();
    }

'''
for sig,name,base in [('unsafe bool ','ParseNativeDirectOutput','Parse'),('void ','BuildNativeStateTaskWithWire','Build'),('void ','ClearNativeReferences','Clear')]:
    new=method(s,sig+name+'(')
    orig=method(old,sig+name+'(').replace('GetFullEntityState(task.Session, task.Uid, task.Meta)','BuildEntityStateOld(task.Session, task.Uid, GameTick.Zero, task.Meta, full: true)').replace('GetEntityState(task.Session, task.Uid, new GameTick(task.BaseTick), task.Meta)','BuildEntityStateOld(task.Session, task.Uid, new GameTick(task.BaseTick), task.Meta)')
    s=s.replace(new,new.replace(name+'(',base+'New('))
    ex+=orig.replace(name+'(',base+'Old(')+'\n\n'
p.write_text(s[:a]+ex+s[a:])
