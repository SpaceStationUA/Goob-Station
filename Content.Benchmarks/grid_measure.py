from pathlib import Path
p=Path('RobustToolbox/Robust.Shared.IntegrationTests/Physics/GridMapTransition_Test.cs')
s=p.read_text()
key='    private static TestState SetupGridChild('
assert s.count(key)==1
s=s.replace(key,r'''    [Test]
    public void IdleGridProbe()
    {
        var path = System.Environment.GetEnvironmentVariable("IDLE_LOG")!;
        var variant = System.Environment.GetEnvironmentVariable("VARIANT")!;
        var batches = new [] {1, 8, 64};
        foreach (var count in batches)
        {
            var state = SetupGridChild();
            var ids = new EntityUid[count];
            ids[0] = state.Grid.Owner;
            for (var i = 1; i < ids.Length; i++)
            {
                var next = state.Maps.CreateGridEntity(state.MapAId);
                state.Maps.SetTile(next, Vector2i.Zero, new Tile(1));
                state.Xforms.SetLocalPosition(next, new Vector2(64*i, 0));
                ids[i] = next.Owner;
            }
            state.Broadphase.FindNewContacts();
            for (var i=0; i<count; i++)
                state.Xforms.SetLocalPosition(ids[i], new Vector2(64*i, 10));
            var queued = state.Physics.MovedGrids.Count;
            var moved = state.Physics.MoveBuffer.Count;
            state.Broadphase.FindNewContacts();
            var left = state.Physics.MovedGrids.Count;
            var frames = 5120/count;
            var samples = new double[27];
            for (var block = -12; block<27; block++)
            {
                var begin = System.Diagnostics.Stopwatch.GetTimestamp();
                for (var i=0; i<frames;i++)
                    state.Broadphase.FindNewContacts();
                var micro = System.Diagnostics.Stopwatch.GetElapsedTime(begin).TotalMicroseconds/frames;
                if (block>=0)
                    samples[block]=micro;
            }
            System.Array.Sort(samples);
            System.IO.File.AppendAllText(path, $"IdleGrid {variant} grids={count} initial={queued} proxies={moved} remaining={left} samples={samples.Length} median_us={samples[13]:F3} p95_us={samples[25]:F3}\n");
        }
        {
            var state = SetupGridChild(bodyType:BodyType.Dynamic,layer:0,mask:0);
            state.Xforms.SetLocalPosition(state.Child, new Vector2(0.125f, 0.5f));
            var other = CreatePhysicsEntity(state.Sim, state.MapAId, new Vector2(9.875f, 10.5f), BodyType.Dynamic, 1, 1);
            var body = state.EntManager.GetComponent<PhysicsComponent>(other);
            var child = state.EntManager.GetComponent<PhysicsComponent>(state.Child);
            state.Physics.SetAwake((other, body), false);
            state.Physics.SetAwake((state.Child, child), false);
            state.Broadphase.FindNewContacts();
            state.Xforms.SetLocalPosition(state.Grid, new Vector2(10, 10));
            state.Broadphase.FindNewContacts();
            var before = body.Awake;
            var entering = CreatePhysicsEntity(state.Sim, state.MapAId, new Vector2(9.75f, 10.5f), BodyType.Dynamic, 1, 1);
            state.Physics.WakeBody(entering);
            state.Broadphase.FindNewContacts();
            var mid = body.Awake;
            state.Physics.CollideContacts();
            System.IO.File.AppendAllText(path, $"GridWake {variant} initially={before} firstPair={mid} contact={body.Awake} total={body.ContactCount}\n");
        }
    }

'''+key)
p.write_text(s)
