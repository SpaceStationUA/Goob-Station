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
for stage in ['PreEngine','NetworkedCVar','Timers','AsyncTasks','PostEngine','GameState']:
    token=f'            using (TickUsage.WithLabels("{stage}").NewTimer())'
    assert token in s,stage
    s=s.replace(token,'            Robust.Shared.GameObjects.RunnerProbe.Last = "' + stage + '";\n'+token)
p.write_text(s)
(root/'Robust.Shared/GameObjects/RunnerProbe.cs').write_text('''using System;
using System.Collections.Generic;
namespace Robust.Shared.GameObjects;
public static class RunnerProbe
{
    public static bool Active;
    public static bool FastGas;
    public static bool VerifyGas;
    public static Action? Move;
    public static Action? After;
    public static string Last = "init";
    public static long ExpectedPathMisses;
    public static readonly long[] Marks = new long[160];
    public static readonly bool SkipRotGas = Environment.GetEnvironmentVariable("NO_ROT_ATMOS") == "1";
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
p=root/'Robust.UnitTesting/RobustIntegrationTest.cs'
s=p.read_text()
for token,stage in [('Input?.Invoke(this, simFrameEvent);','input'),('Tick?.Invoke(this, simFrameEvent);','tick'),('Update?.Invoke(this, simFrameEvent);','frame'),('_channelWriter.TryWrite(new AckTicksMessage(msg.MessageId));','ack')]:
    assert token in s
    s=s.replace(token,'Robust.Shared.GameObjects.RunnerProbe.Last = "' + stage + '"; ' + token,1)
p.write_text(s)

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
    s=s[:start]+part+s[end:]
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

p=Path('Content.Server/Atmos/Rotting/RottingSystem.cs')
s=p.read_text()
marker='            var tileMix = _atmosphere.GetTileMixture(uid, excite: true);'
assert s.count(marker)==1
s=s.replace(marker,'''            global::Robust.Shared.GameObjects.RunnerProbe.Marks[145]++;
            if (global::Robust.Shared.GameObjects.RunnerProbe.SkipRotGas)
                continue;
'''+marker+'''
            if (tileMix != null)
                global::Robust.Shared.GameObjects.RunnerProbe.Marks[146]++;''')
p.write_text(s)
