from pathlib import Path
import subprocess
trace=Path(__file__).resolve().parent
for name in ('instrument','manifolds'):
    subprocess.run(['python3',trace/(name+'.py')],check=True)
systems=Path('RobustToolbox/Robust.Shared/Physics/Systems')
def edit(name,edits):
    f=systems/name
    s=f.read_text()
    for exact,replacement in edits:
        assert s.count(exact)==1,(exact,s.count(exact))
        s=s.replace(exact,replacement)
    f.write_text(s)
def before(text,i):
    prefix=text[:len(text)-len(text.lstrip())]
    return (text,prefix+'PirateMark('+str(i)+');\n'+text)
edit('SharedPhysicsSystem.cs',[
    before('                using (_prof.Group("Broadphase", Color.Cyan))',1),
    before('                using (_prof.Group("Collide", Color.Orange))',2),
    before('                using (_prof.Group("Solve", Color.Red))',5),
    before('                using (_prof.Group("PostSolve", Color.Yellow))',11)])
edit('SharedPhysicsSystem.Contacts.cs',[
    before('        var workStart = PirateProcess();',3),
    before('        PirateWall += (long) System.Diagnostics.Stopwatch.GetElapsedTime(waitStart).TotalNanoseconds;',4)])
edit('SharedPhysicsSystem.Island.cs',[
    ('    public static int PirateIslandMode;', '''    public static bool PirateTraced;
    public static readonly long[] PirateW = new long[13];
    public static readonly long[] PirateM = new long[13];
    public static readonly long[] PirateP = new long[13];
    public static void PirateMark(int i)
    {
        if (!PirateTraced && i != 0 && i != 12) return;
        PirateW[i] = System.Diagnostics.Stopwatch.GetTimestamp();
        PirateM[i] = PirateClock();
        PirateP[i] = PirateProcess();
    }
    public static int PirateIslandMode;'''),
    before('            PirateBuild += PirateClock()-start;',6),
    before('        if (!TrySolveIslandsNative(frameTime, dtRatio, invDt, prediction, in data, islands.Length, totalBodies,',7),
    before('        // Update data sequentially',8),
    before('        var startReturn = PirateClock();',9),
    before('        PirateReturn += PirateClock()-startReturn;',10)])
