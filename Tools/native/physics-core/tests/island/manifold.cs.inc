    public static int PirateManifoldMode;
    private readonly ManifoldsJobOriginal _originalJob = new();
    public static Func<long> PirateProcess = () => 0L;
    public static long PirateJobs;
    public static long PirateCount;
    public static long PirateWall;
    public static long PirateMain;
    public static long PirateProcessWork;
    public static readonly int[,,] PirateShapes = new int[2,4,4];
    public static int PirateStarts;
    public static int PirateWakes;
    public static int PirateEnds;
    public static int PirateTouched;
    public static int PirateZero;
    public static int PirateChecked;
    public static int PirateGrand;
    public static int PirateGrid;
    public static string PirateShapeStats()
    {
        var text = new System.Text.StringBuilder();
        for (var sensor=0;sensor<2;sensor++)
        for (var a=0;a<4;a++)
        for (var b=0;b<4;b++)
        {
            var n = PirateShapes[sensor,a,b];
            if (n!=0)
                text.Append($" {(sensor==0 ? "hard" : "sensor")}-{(ShapeType)a}-{(ShapeType)b}={n}");
        }
        return text.ToString();
    }

    public void PirateProbeTransforms(EntityUid[] ids)
    {
        var cache = new ManifoldParent();
        foreach (var id in ids)
        {
            var xf = XformQuery.GetComponent(id);
            ValidateTransform(id, xf, ref cache);
            ValidateTransform(id, null, ref cache);
        }
    }

    private Transform ValidateTransform(EntityUid uid, TransformComponent? xf, ref ManifoldParent cache)
    {
        var expected = GetPhysicsTransform(uid,xf);
        var actual = GetManifoldTransform(uid,xf,ref cache);
        if (BitConverter.SingleToInt32Bits(expected.Position.X) != BitConverter.SingleToInt32Bits(actual.Position.X)
            || BitConverter.SingleToInt32Bits(expected.Position.Y) != BitConverter.SingleToInt32Bits(actual.Position.Y)
            || BitConverter.SingleToInt32Bits(expected.Quaternion2D.C) != BitConverter.SingleToInt32Bits(actual.Quaternion2D.C)
            || BitConverter.SingleToInt32Bits(expected.Quaternion2D.S) != BitConverter.SingleToInt32Bits(actual.Quaternion2D.S))
            throw new InvalidOperationException($"Transform mismatch on {uid}");
        PirateChecked++;
        if (expected.Quaternion2D.S == 0f && expected.Quaternion2D.C==1f) PirateZero++;
        if (xf!=null && xf.ParentUid!=xf.MapUid && xf.ParentUid.IsValid())
        {
            if (cache.Simple) PirateGrid++; else PirateGrand++;
        }
        return actual;
    }

    private void CheckManifolds(Contact[] contacts, int count, ContactStatus[] status, bool[] wake, FixedArray4<Vector2>[] points, int batch)
    {
        var w=PirateWriter!;
        var cache = new ManifoldParent();
        w.Write(count);
        for (var i=0;i<count;i++)
        {
            if (i%batch==0) cache=default;
            var c=contacts[i];
            w.Write(c.Enabled);
            w.Write((int)status[i]);
            w.Write(wake[i]);
            if (!c.Enabled) continue;
            ValidateTransform(c.EntityA,c.XformA,ref cache);
            ValidateTransform(c.EntityB,c.XformB,ref cache);
            var a=c.FixtureA!;
            var b=c.FixtureB!;
            PirateShapes[a.Hard && b.Hard ? 0 : 1, (int)a.Shape.ShapeType,(int)b.Shape.ShapeType]++;
            if (wake[i]) PirateWakes++;
            if (c.IsTouching) PirateTouched++;
            w.Write(c.EntityA.Id);
            w.Write(c.EntityB.Id);
            w.Write(c.FixtureAId);
            w.Write(c.FixtureBId);
            w.Write(c.ChildIndexA);
            w.Write(c.ChildIndexB);
            w.Write(c.IsTouching);
            ref var m=ref c.Manifold;
            w.Write(m.PointCount);
            w.Write((byte)m.Type);
            w.Write(m.LocalNormal.X);
            w.Write(m.LocalNormal.Y);
            w.Write(m.LocalPoint.X);
            w.Write(m.LocalPoint.Y);
            for (var k=0;k<m.PointCount;k++)
            {
                var pt=m.Points.AsSpan[k];
                w.Write(pt.Id.Key);
                w.Write(pt.LocalPoint.X);
                w.Write(pt.LocalPoint.Y);
                w.Write(pt.NormalImpulse);
                w.Write(pt.TangentImpulse);
            }
            if (status[i]==ContactStatus.EndTouching) PirateEnds++;
            if (status[i]!=ContactStatus.StartTouching) continue;
            PirateStarts++;
            foreach (var pt in points[i].AsSpan)
            {
                w.Write(pt.X);
                w.Write(pt.Y);
            }
        }
    }
