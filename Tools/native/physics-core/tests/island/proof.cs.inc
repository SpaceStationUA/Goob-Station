    // Benchmark only. Replay the baseline and candidate on the same tick.
    // Apply movement, sleep and game events once after comparing every output.
    public static long PirateProofs, PirateSolveBytes, PirateContactBytes;
    private bool _pirateReplay;
    private Entity<PhysicsComponent, TransformComponent>[]? _pirateSeeds;

    private static long PirateCompare(string phase, System.IO.MemoryStream left, System.IO.MemoryStream right)
    {
        var a = left.GetBuffer().AsSpan(0, (int)left.Length);
        var b = right.GetBuffer().AsSpan(0, (int)right.Length);
        if (!a.SequenceEqual(b))
        {
            int i = 0;
            while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
            throw new InvalidOperationException($"{phase} mismatch frame={PirateProofs} first={i} lengths={a.Length}/{b.Length}");
        }
        return a.Length;
    }

    private void PirateReplaySolve(float frameTime, float dtRatio, float invDt, bool prediction)
    {
        using var left = new System.IO.MemoryStream(65536);
        using var right = new System.IO.MemoryStream(65536);
        using var lw = new System.IO.BinaryWriter(left);
        using var rw = new System.IO.BinaryWriter(right);
        var output = PirateWriter!;
        var target = PirateIslandMode;
        PirateWriter = lw;
        PirateIslandMode = 0;
        _pirateReplay = true;
        BuildIslands(prediction);
        _pirateSeeds = _awakeBodyList.ToArray();
        PirateCheck(false);
        var sleeps = new List<(PhysicsComponent Body, float Sleep)>();
        var contacts = new List<(Contact Contact, Robust.Shared.Physics.Collision.Manifold State)>();
        foreach (var island in _islands)
        {
            foreach (var e in island.Bodies) sleeps.Add((e.Comp1, e.Comp1.SleepTime));
            foreach (var c in island.Contacts) contacts.Add((c, c.Manifold));
        }
        SolveIslands(frameTime, dtRatio, invDt, prediction);
        foreach (var (body, sleep) in sleeps)
            if (body.BodyType != BodyType.Static) SetSleepTime(body, sleep);
        foreach (var (contact, manifold) in contacts)
        {
            contact.Manifold = manifold;
            contact.Flags &= ~ContactFlags.Island;
        }
        foreach (var island in _islands) ReturnIsland(in island);
        Cleanup(frameTime);
        PirateCleared();
        _islands.Clear();

        PirateWriter = rw;
        PirateIslandMode = target;
        _pirateReplay = false;
        BuildIslands(prediction);
        _pirateSeeds = null;
        PirateCheck(false);
        SolveIslands(frameTime, dtRatio, invDt, prediction);
        PirateSolveBytes += PirateCompare("Island input and solver output", left, right);
        PirateProofs++;
        PirateWriter = output;
    }

    private void PirateOutput(int count)
    {
        var w = PirateWriter!;
        var job = _solveIslandsJob;
        w.Write(count);
        foreach (var island in _islands)
        {
            w.Write(island.Offset);
            w.Write(island.PositionSolved);
            w.Write(island.BrokenJoints.Count);
            foreach (var (joint, error) in island.BrokenJoints)
            {
                w.Write(joint.BodyAUid.Id);
                w.Write(joint.BodyBUid.Id);
                w.Write(error);
            }
        }
        for (var i=0;i<count;i++)
        {
            w.Write(job.SolvedPositions[i].X);
            w.Write(job.SolvedPositions[i].Y);
            w.Write(job.SolvedAngles[i]);
            w.Write(job.LinearVelocities[i].X);
            w.Write(job.LinearVelocities[i].Y);
            w.Write(job.AngularVelocities[i]);
            w.Write(job.SleepStatus[i]);
        }
        PirateCheck(true);
    }
