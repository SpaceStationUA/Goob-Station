    public static int PirateIslandMode;
    public static long PirateBuild;
    public static long PirateReturn;
    public static long PirateTotalBodies;
    public static long PirateLone;
    public static long PirateMulti;
    public static long PirateContacts;
    public static long PirateJoints;
    public static Func<long> PirateClock = () => 0L;
    public static System.IO.BinaryWriter? PirateWriter;
    private readonly List<PhysicsComponent> _pirateCheckBodies = new();

    private void PirateCheck(bool after)
    {
        var w = PirateWriter!;
        w.Write(_islands.Count);
        foreach (var island in _islands)
        {
            w.Write(island.Index);
            w.Write(island.LoneIsland);
            w.Write(island.Bodies.Count);
            w.Write(island.Contacts.Count);
            w.Write(island.Joints.Count);
            if (!after)
            {
                PirateTotalBodies += island.Bodies.Count;
                if (island.LoneIsland) PirateLone += island.Bodies.Count;
                PirateContacts += island.Contacts.Count;
                PirateJoints += island.Joints.Count;
            }
            for (var i = 0; i < island.Bodies.Count; i++)
            {
                var ent = island.Bodies[i];
                var body = ent.Comp1;
                if (!after)
                {
                    _pirateCheckBodies.Add(body);
                    if (body.IslandIndex.Count > 1) PirateMulti++;
                    if ((PirateIslandMode & 1) != 0 && body.IslandFastId == island.Index && body.IslandIndex.ContainsKey(island.Index))
                        throw new InvalidOperationException("Unexpected duplicate dictionary entry");
                }
                if (GetIslandIndex(body, island.Index) != i)
                    throw new InvalidOperationException("Incorrect island lookup");
                w.Write(ent.Owner.Id);
                w.Write((byte)body.BodyType);
                w.Write(body.Island);
                w.Write(body.Awake);
                w.Write(body.SleepTime);
                w.Write(body.LinearVelocity.X);
                w.Write(body.LinearVelocity.Y);
                w.Write(body.AngularVelocity);
                w.Write(body.Force.X);
                w.Write(body.Force.Y);
                w.Write(body.Torque);
                w.Write(ent.Comp2._localPosition.X);
                w.Write(ent.Comp2._localPosition.Y);
                w.Write(ent.Comp2._localRotation.Theta);
            }
            foreach (var c in island.Contacts)
            {
                w.Write(c.EntityA.Id);
                w.Write(c.EntityB.Id);
                w.Write(c.FixtureAId);
                w.Write(c.FixtureBId);
                w.Write((byte)c.Flags);
                w.Write(c.Manifold.PointCount);
                var points = c.Manifold.Points.AsSpan;
                for (var i=0;i<c.Manifold.PointCount;i++)
                {
                    w.Write(points[i].NormalImpulse);
                    w.Write(points[i].TangentImpulse);
                }
            }
            foreach (var pair in island.Joints)
            {
                w.Write(pair.Joint.BodyAUid.Id);
                w.Write(pair.Joint.BodyBUid.Id);
            }
        }
    }

    private void PirateCleared()
    {
        foreach (var body in _pirateCheckBodies)
        {
            if ((!body.Deleted && body.Island) || body.IslandFastId != -1 || body.IslandFastIndex != -1 || body.IslandIndex.Count != 0)
                throw new InvalidOperationException("Stale body state after cleanup");
        }
        _pirateCheckBodies.Clear();
    }
