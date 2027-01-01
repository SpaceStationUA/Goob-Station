# SPDX-License-Identifier: MIT
from pathlib import Path
import sys
root=Path(sys.argv[1])
p=root/'Robust.Server/BaseServer.cs'
s=p.read_text()
start='            ServerCurTick.Set(_time.CurTick.Value);'
assert s.count(start)==1
s=s.replace(start,'''            var runner = Robust.Shared.GameObjects.RunnerProbe.Active;
            var before = runner ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
            if (runner)
            {
                Robust.Shared.GameObjects.RunnerProbe.Move!();
                Robust.Shared.GameObjects.RunnerProbe.Add("Prepare", before);
            }
'''+start)
end='                _stateManager.SendGameStateUpdate();'
assert s.count(end)==1
s=s.replace(end,'''                var beforePvs = runner ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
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
    public static long ExpectedPathMisses;
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> Drops = new();
    public static bool NoRoute(string name)
    {
        if(name is "AStarNoPoly" or "AStarOtherGrid" or "BfsNoPoly")
            System.Threading.Interlocked.Increment(ref ExpectedPathMisses);
        Drops.AddOrUpdate(name, 1, static (_,v) => v+1);
        return false;
    }
    public static void CountDrop(string name) => Drops.AddOrUpdate(name,1,static (_,v)=>v+1);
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

# A dummy ticker has no round record. Skip the out-of-round statistical write for both builds.
p = Path('Content.Server/GameTicking/GameTicker.Player.cs')
s = p.read_text()
assert s.count('            _db.AddRoundPlayers(RoundId, session.UserId);') == 2
p.write_text(s.replace('            _db.AddRoundPlayers(RoundId, session.UserId);','            if (RoundId != 0) _db.AddRoundPlayers(RoundId, session.UserId);'))
p=Path('Content.Server/NPC/Pathfinding/PathfindingSystem.Native.cs')
s=p.read_text()
for method, reasons in [('AStar',['NoPoly','OtherGrid','MissingGraph','Owner','BadNode','PolyId']), ('Bfs',['NoPoly','MissingGraph','Owner','BadNode','PolyId'])]:
    start=s.index('    private bool TryPrepare'+method+'(')
    end=s.index('        scratch.EnsureNodeCapacity',start)
    part=s[start:end]
    assert part.count('return false;')==len(reasons)
    for reason in reasons:
        part=part.replace('return false;',f'return Robust.Shared.GameObjects.RunnerProbe.NoRoute("{method}{reason}");',1)
    invalid='startPoly != null && endPoly != null' if method=='AStar' else 'startPoly != null'
    part=part.replace(f'NoRoute("{method}NoPoly")',f'NoRoute({invalid} ? "{method}InvalidPoly" : "{method}NoPoly")')
    s=s[:start]+part+s[end:]
for name in ['AStar','Bfs']:
    i=s.index('        var status = _nativeSolve'+name+'(ref args);')
    j=s.index('            Interlocked.Increment(ref _nativeFallbacks);',i)
    part=s[i:j]
    assert 'if (_readTrap?.Invoke() is > 0)' in part
    part=part.replace('if (_readTrap?.Invoke() is > 0)','var trapped = _readTrap?.Invoke() is > 0; if (trapped)')
    s=s[:i]+part+'            Robust.Shared.GameObjects.RunnerProbe.CountDrop(trapped ? "'+name+'Trap" : "'+name+'Status"+status);\n'+s[j:]
p.write_text(s)
for where,file,token in [
    ('bp',root/'Robust.Server/Physics/PhysicsNativeBroadphase.cs','Interlocked.Increment(ref _fallbacks);'),
    ('solver',root/'Robust.Server/GameObjects/EntitySystems/PhysicsSystem.Native.cs','Interlocked.Increment(ref _solverFallbacks);'),
    ('power',Path('Content.Server/Power/EntitySystems/PowerNetSystem.Native.cs'),'_nativeFallbacks++;'),
    ('atmos',Path('Content.Server/Atmos/EntitySystems/AtmosphereSystem.Native.cs'),'_nativeFallbacks++;'),
    ('path',Path('Content.Server/NPC/Pathfinding/PathfindingSystem.Native.cs'),'Interlocked.Increment(ref _nativeFallbacks);'),
    ('request',Path('Content.Server/NPC/Pathfinding/PathfindingSystem.cs'),'Interlocked.Increment(ref _nativeFallbacks);')]:
    lines=file.read_text().splitlines(keepends=True)
    assert any(token in ln for ln in lines),file
    for ix,ln in enumerate(lines):
        if token in ln:
            lines[ix]=ln.replace(token,'{ '+token+' Robust.Shared.GameObjects.RunnerProbe.CountDrop("'+where+str(ix+1)+'"); }')
    file.write_text(''.join(lines))

def edit(file, old, new, count=1):
    file = root/file
    s=file.read_text()
    assert s.count(old)==count,(file,old,s.count(old))
    file.write_text(s.replace(old,new))
rp='Robust.Shared/GameObjects/RunnerProbe.cs'
edit(rp,'    public static bool Active;', '''    public static bool Active;
    public static bool Fast;
    public static long PrepareReplay, EncodeReplay, CompressReplay, WriteReplay, ReplayWait, Bytes, Frames;
    public static long Start() => System.Diagnostics.Stopwatch.GetTimestamp();
    public static void Sum(ref long total, long t) => System.Threading.Interlocked.Add(ref total,Start()-t);
    public static Robust.Shared.ContentPack.IWritableDirProvider Disk()
        => new Robust.Shared.ContentPack.WritableDirProvider(System.IO.Directory.CreateDirectory(
            System.IO.Path.Combine(System.IO.Path.GetTempPath(), "bench-replay-"+Environment.ProcessId)),false);
''')
rp='Robust.Server/Replays/ReplayRecordingManager.cs'
edit(rp,'        var state = _pvs.ComputeSessionState(_pvsSession);', '''        var tick = RunnerProbe.Start();
        var state = _pvs.ComputeSessionState(_pvsSession);
        RunnerProbe.Sum(ref RunnerProbe.PrepareReplay, tick);
        RunnerProbe.Frames++;
        tick = RunnerProbe.Start();''')
edit(rp,'        Update(state);','''        Update(state);
        RunnerProbe.Sum(ref RunnerProbe.EncodeReplay, tick);''')
rp='Robust.Shared/Replays/SharedReplayRecordingManager.Write.cs'
edit(rp,'using System;','using System;\nusing Robust.Shared.GameObjects;')
edit(rp,'                var bound = ZStd.CompressBound(length);','''                var tick = RunnerProbe.Start();
                var bound = ZStd.CompressBound(length);''')
edit(rp,'                BitConverter.TryWriteBytes(buf, length);','''                RunnerProbe.Sum(ref RunnerProbe.CompressReplay,tick);
                Interlocked.Add(ref RunnerProbe.Bytes,length);
                tick=RunnerProbe.Start();
                BitConverter.TryWriteBytes(buf, length);''')
edit(rp,'                using var stream = entry.Open();\n                stream.Write(buf, 0, compressedLength + 4);','''                using (var stream = entry.Open())
                    stream.Write(buf, 0, compressedLength + 4);
                RunnerProbe.Sum(ref RunnerProbe.WriteReplay,tick);''')
edit(rp,'            task.AsTask().Wait();','''            var tick = RunnerProbe.Start();
            task.AsTask().Wait();
            RunnerProbe.Sum(ref RunnerProbe.ReplayWait,tick);''')
rp='Robust.Server/GameStates/PvsSystem.GetStates.cs'
edit(rp, '        var toSend = _uidSetPool.Get();','''        var single = RunnerProbe.Fast && session == null && fromTick != GameTick.Zero && toTick.Value - fromTick.Value == 1;
        var toSend = single ? null : _uidSetPool.Get();''')
edit(rp,'DebugTools.Assert(toSend.Count == 0);','DebugTools.Assert(toSend == null || toSend.Count == 0);')
edit(rp,'if (!toSend.Add(uid) || !_metaQuery.TryGetComponent(uid, out var md))','if ((toSend != null && !toSend.Add(uid)) || !_metaQuery.TryGetComponent(uid, out var md))',2)
edit(rp,'        _uidSetPool.Return(toSend);','        if (toSend != null) _uidSetPool.Return(toSend);')
