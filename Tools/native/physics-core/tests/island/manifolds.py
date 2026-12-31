from pathlib import Path
import subprocess
root=Path('RobustToolbox')
trace=Path(__file__).resolve().parent
shared=root/'Robust.Shared/Physics/Systems/SharedPhysicsSystem.Island.cs'
contacts=root/'Robust.Shared/Physics/Systems/SharedPhysicsSystem.Contacts.cs'
s=shared.read_text()
profile=(trace/'profile.cs.inc').read_text()
profile=profile[:profile.index('                    if ((PirateIslandMode')] + profile[profile.index('                }\n                if (GetIslandIndex'):]
s=s.replace('    private void Solve(float frameTime,',profile+'\n    private void Solve(float frameTime,')
s=s.replace('            BuildIslands(prediction);','''            var start = PirateClock();
            BuildIslands(prediction);
            PirateBuild += PirateClock()-start;
            if (PirateWriter != null)
                PirateCheck(false);''',1)
start=s.index('    private void Solve(float frameTime,')
end=s.index('    private void BuildIslands(bool prediction)',start)
solve=s[start:end].replace('        foreach (var island in _islands)','''        if (PirateWriter != null)
            PirateCheck(true);
        var startReturn = PirateClock();
        foreach (var island in _islands)''')
solve=solve.replace('        Cleanup(frameTime);','''        Cleanup(frameTime);
        PirateReturn += PirateClock()-startReturn;
        if (PirateWriter != null)
            PirateCleared();''')
shared.write_text(s[:start]+solve+s[end:])
def apply(file):
    subprocess.run(['git','apply','--unidiff-zero',trace/file],check=True,cwd=root)
apply("batching.patch")
limit=contacts.read_text()
apply("cache.patch")
both=contacts.read_text()
orig=limit[limit.index('    private sealed class ManifoldsJob'):limit.index('    /// <summary>',limit.index('    private void UpdateContact('))]
orig=orig.replace('class ManifoldsJob','class ManifoldsJobOriginal').replace('UpdateContact(','UpdateContactOriginal(')
start=both.index('        // Pirate: split larger contact sets')
end=both.index("        // Can't do this during UpdateContacts", start)
dispatch="""        var profile = PirateIslandMode;
        var batch = ContactsPerThread;
        if ((profile & 1) != 0)
        {
            var workers = Math.Max(1, Math.Min(Environment.ProcessorCount, _parallel.ParallelProcessCount));
            var batches = workers * 2;
            batch = Math.Max(ContactsPerThread, 1 + (count - 1) / batches);
        }
        var workStart = PirateProcess();
        var mainStart = PirateClock();
        var waitStart = System.Diagnostics.Stopwatch.GetTimestamp();
        if ((profile & 2) == 0)
        {
            _originalJob.BatchSize = batch;
            _originalJob.Physics = this;
            _originalJob.Status = status;
            _originalJob.WorldPoints = worldPoints;
            _originalJob.Contacts = contacts;
            _originalJob.Wake = wake;
            _parallel.ProcessNow(_originalJob, count);
        }
        else
        {
            _manifoldsJob.BatchSize = batch;
            _manifoldsJob.Physics = this;
            _manifoldsJob.Status = status;
            _manifoldsJob.WorldPoints = worldPoints;
            _manifoldsJob.Contacts = contacts;
            _manifoldsJob.Wake = wake;
            _parallel.ProcessNow(_manifoldsJob, count);
        }
        PirateWall += (long) System.Diagnostics.Stopwatch.GetElapsedTime(waitStart).TotalNanoseconds;
        PirateMain += PirateClock()-mainStart;
        PirateProcessWork += PirateProcess()-workStart;
        PirateCount += count;
        PirateJobs += count<=2*batch?1:1+(count-1)/batch;
        if (PirateWriter != null)
            CheckManifolds(contacts,count,status,wake,worldPoints,batch);

"""
s=both[:start]+dispatch+both[end:]
s=s.replace('    private sealed class ManifoldsJob :',(trace/'manifold.cs.inc').read_text()+'\n'+orig+'    private sealed class ManifoldsJob :',1)
contacts.write_text(s)
