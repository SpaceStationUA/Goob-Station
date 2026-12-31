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
    label='true' if name=='Bfs' else 'false'
    before='        if (status != PathNativeConstants.StatusPath'
    assert part.count(before)==1
    part=part.replace(before,'        RouteProbe.Compare('+label+', nativeQuery, status);\n'+before)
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

# Count real queries where the retired float calculation would have selected
# another polygon. Never read the array at the computed legacy index.
p=Path('Content.Server/NPC/Pathfinding/PathfindingSystem.cs')
s=p.read_text()
before='            var chunkPos = tile - origin * ChunkSize;'
assert s.count(before)==1
p.write_text(s.replace(before,before+"""
            var priorX = (int)MathHelper.Mod(localPos.X, ChunkSize);
            var priorY = (int)MathHelper.Mod(localPos.Y, ChunkSize);
            if (priorX != chunkPos.X || priorY != chunkPos.Y)
            {
                var oldIndex = priorX * ChunkSize + priorY;
                Robust.Shared.GameObjects.RunnerProbe.CountDrop((uint)oldIndex >= (uint)chunk.Polygons.Length ? "RetiredIndexThrew" : "RetiredIndexDifferent");
            }"""))
