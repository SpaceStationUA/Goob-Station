from pathlib import Path
import subprocess
root=Path('RobustToolbox')
trace=Path(__file__).resolve().parent
subprocess.run(['python3', trace/'instrument.py'],check=True)
subprocess.run(['python3', trace/'manifolds.py'],check=True)
shared=root/'Robust.Shared/Physics/Systems/SharedPhysicsSystem.Island.cs'
contacts=root/'Robust.Shared/Physics/Systems/SharedPhysicsSystem.Contacts.cs'
s=shared.read_text()
s=s.replace('    public static int PirateIslandMode;', (trace/'proof.cs.inc').read_text()+'    public static int PirateIslandMode;')
start=s.index('        using (_prof.Group("Build Islands"))')
end=s.index('        if (PirateWriter != null)\n            PirateCheck(true);',start)
s=s[:start]+'''        if (PirateWriter != null)
            PirateReplaySolve(frameTime, dtRatio, invDt, prediction);
        else
        {
            var start = PirateClock();
            BuildIslands(prediction);
            PirateBuild += PirateClock()-start;
            SolveIslands(frameTime, dtRatio, invDt, prediction);
        }

'''+s[end:]
s=s.replace('                PirateTotalBodies += island.Bodies.Count;', '                if (!_pirateReplay) PirateTotalBodies += island.Bodies.Count;')
s=s.replace('if (island.LoneIsland) PirateLone','if (!_pirateReplay && island.LoneIsland) PirateLone')
s=s.replace('                PirateContacts +=','                if (!_pirateReplay) PirateContacts +=')
s=s.replace('                PirateJoints +=','                if (!_pirateReplay) PirateJoints +=')
s=s.replace('if (body.IslandIndex.Count > 1) PirateMulti++', 'if (!_pirateReplay && body.IslandIndex.Count + (body.IslandFastId >= 0 ? 1 : 0) > 1) PirateMulti++')
s=s.replace('            w.Write(island.Index);','            w.Write(island.MapUid.Id);\n            w.Write(island.Index);',1)
s=s.replace('        _awakeBodyList.AddRange(AwakeBodies);','''        if (_pirateSeeds != null) _awakeBodyList.AddRange(_pirateSeeds);
        else _awakeBodyList.AddRange(AwakeBodies);''')
s=s.replace('if (original != joint)','if (!_pirateReplay && original != joint)')
s=s.replace('        // Update data sequentially','''        if (PirateWriter != null)
        {
            PirateOutput(totalBodies);
            if (_pirateReplay) return;
        }
        // Update data sequentially''')
shared.write_text(s)

s=contacts.read_text()
s=s.replace('        var workStart = PirateProcess();','''        using var expected = PirateWriter != null ? new System.IO.MemoryStream(65536) : null;
        using var actual = PirateWriter != null ? new System.IO.MemoryStream(65536) : null;
        var output = PirateWriter;
        if (output != null)
        {
            var saved = new (Manifold Manifold, bool Touching, bool Enabled, ContactFlags Flags)[count];
            for (var j = 0; j < count; j++)
            {
                var c = contacts[j];
                saved[j] = (c.Manifold, c.IsTouching, c.Enabled, c.Flags);
            }
            _originalJob.BatchSize = ContactsPerThread;
            _originalJob.Physics = this;
            _originalJob.Status = status;
            _originalJob.WorldPoints = worldPoints;
            _originalJob.Contacts = contacts;
            _originalJob.Wake = wake;
            _parallel.ProcessNow(_originalJob, count);
            PirateWriter = new System.IO.BinaryWriter(expected!, System.Text.Encoding.UTF8, true);
            CheckManifolds(contacts,count,status,wake,worldPoints,ContactsPerThread, false);
            PirateWriter.Dispose();
            PirateWriter = output;
            for (var j = 0; j < count; j++)
            {
                var c = contacts[j];
                (c.Manifold, c.IsTouching, c.Enabled, c.Flags) = saved[j];
            }
            Array.Clear(wake, 0, count);
            Array.Clear(status, 0, count);
            Array.Clear(worldPoints, 0, count);
        }
        var workStart = PirateProcess();''')
s=s.replace('''        if (PirateWriter != null)
            CheckManifolds(contacts,count,status,wake,worldPoints,batch);''','''        if (output != null)
        {
            PirateWriter = new System.IO.BinaryWriter(actual!, System.Text.Encoding.UTF8, true);
            CheckManifolds(contacts,count,status,wake,worldPoints,batch, true);
            PirateWriter.Dispose();
            PirateWriter = output;
            PirateContactBytes += PirateCompare("Manifolds and wake flags", expected!, actual!);
        }''')
s=s.replace('FixedArray4<Vector2>[] points, int batch)', 'FixedArray4<Vector2>[] points, int batch, bool collect)')
s=s.replace('            w.Write(c.Enabled);','            w.Write((byte)c.Flags);\n            w.Write(c.Enabled);')
start=s.index('            ValidateTransform(c.EntityA')
end=s.index('            w.Write(c.EntityA.Id);',start)
s=s[:start]+'            if (collect)\n            {\n'+s[start:end]+'            }\n'+s[end:]
s=s.replace('if (status[i]==ContactStatus.EndTouching) PirateEnds++;','if (collect && status[i]==ContactStatus.EndTouching) PirateEnds++;')
s=s.replace('            PirateStarts++;','            if (collect) PirateStarts++;')
contacts.write_text(s)
