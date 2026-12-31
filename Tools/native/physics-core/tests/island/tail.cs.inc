        private void RunIslands(NativeCompareCounters counters, IRobustRandom rng)
        {
            const int rounds=48;
            const int end=12;
            const int recordSize=17+3*end;
            var recording = new int[rounds*2*_measureTicks*recordSize];
            var cursor=0;
            var w = SharedPhysicsSystem.PirateW;
            var m = SharedPhysicsSystem.PirateM;
            var p = SharedPhysicsSystem.PirateP;
            SharedPhysicsSystem.PirateClock=()=>CpuNanos(3);
            SharedPhysicsSystem.PirateProcess=()=>CpuNanos(2);
            if (Stopwatch.Frequency != 1_000_000_000L)
                throw new InvalidOperationException("Linux nanosecond stopwatch expected");
            ConfigureThreads(6,45);
            ValidateConfig(6,1,45);
            Console.WriteLine($"TAIL_CONFIG rounds={rounds} frames={_measureTicks} warm={_warmupTicks} words={recordSize} hz=45 min={TargetMinTickrate} substeps={_harness.GetSubsteps()} cores={Environment.ProcessorCount} workers={_parallel.ParallelProcessCount}");
            for (var round=-4;round<rounds;round++)
            {
                // Independent AB and BA pairs with both coarse and detailed probes.
                var detailed = ((round >> 1) & 1) != 0;
                var backend = round < -2 ? 1 : 2;
                _cfg.SetCVar(PhysicsNativeCVars.BroadphaseNative,backend);
                _cfg.SetCVar(PhysicsNativeCVars.SolverNative,backend);
                for (var k=0;k<2;k++)
                {
                    int variant = (round+k)&1;
                    SharedPhysicsSystem.PirateIslandMode = variant == 0 ? 0 : 3;
                    SharedPhysicsSystem.PirateManifoldMode = variant == 0 ? 0 : 2;
                    SharedPhysicsSystem.PirateTraced = detailed;
                    rng.SetSeed(DefaultSeed);
                    ResetScene(_trackedBodies, _xformSys, _physics);
                    for (var t=-_warmupTicks;t<_measureTicks;t++)
                    {
                        if (t==0) counters.Reset();
                        _timing.CurTick = new GameTick(_timing.CurTick.Value+1);
                        PrepareTick(_trackedBodies, _physics, _xformSys,t+_warmupTicks);
                        var oldCount=SharedPhysicsSystem.PirateCount;
                        var oldJobs=SharedPhysicsSystem.PirateJobs;
                        var oldMoves=_harness.MoveBuffer.Count;
                        var gc0=GC.CollectionCount(0);
                        var gc1=GC.CollectionCount(1);
                        var gc2=GC.CollectionCount(2);
                        var pauses=GC.GetTotalPauseDuration().Ticks;
                        var alloc=GC.GetAllocatedBytesForCurrentThread();
                        SharedPhysicsSystem.PirateMark(0);
                        _harness.ControlUpdate(1f/45f);
                        SharedPhysicsSystem.PirateMark(end);
                        if (t<0 || round<0) continue;
                        recording[cursor++]=round;
                        recording[cursor++]=variant;
                        recording[cursor++]=k;
                        recording[cursor++]=t;
                        recording[cursor++]=_physics.AwakeBodies.Count;
                        recording[cursor++]=_harness.GetContactCount();
                        recording[cursor++]=(int)(SharedPhysicsSystem.PirateCount-oldCount);
                        recording[cursor++]=(int)(SharedPhysicsSystem.PirateJobs-oldJobs);
                        recording[cursor++]=oldMoves;
                        recording[cursor++]=GC.CollectionCount(0)-gc0;
                        recording[cursor++]=GC.CollectionCount(1)-gc1;
                        recording[cursor++]=GC.CollectionCount(2)-gc2;
                        recording[cursor++]=(int)((GC.GetTotalPauseDuration().Ticks-pauses)*100L);
                        recording[cursor++]=(int)(GC.GetAllocatedBytesForCurrentThread()-alloc);
                        recording[cursor++]=(int)(w[end]-w[0]);
                        recording[cursor++]=(int)(m[end]-m[0]);
                        recording[cursor++]=(int)(p[end]-p[0]);
                        for (var j=1;j<=end;j++)
                        {
                            if (detailed && w[j]<w[j-1])
                                throw new InvalidOperationException($"Missing phase {j} or previous phase {round} {k} {t}");
                            recording[cursor++]=detailed ? (int)(w[j]-w[j-1]) : 0;
                            recording[cursor++]=detailed ? (int)(m[j]-m[j-1]) : 0;
                            recording[cursor++]=detailed ? (int)(p[j]-p[j-1]) : 0;
                        }
                    }
                    counters.AssertBackend("45 Hz paired",backend,backend);
                    Console.WriteLine($"TAIL_BLOCK round={round} order={k} id={variant} trace={detailed} queries={counters.GetBpLong("NativeContactQueries")} islands={counters.GetSolverLong("NativeIslands")}");
                }
            }
            if (cursor!=recording.Length)
                throw new InvalidOperationException("Incomplete recording");
            using var output=File.Create(Path.Combine(Environment.GetEnvironmentVariable("RECORD_DIR")!,"tail.bin"));
            output.Write(MemoryMarshal.AsBytes(recording.AsSpan()));
            Console.WriteLine($"TAIL_RECORDED frames={rounds*2*_measureTicks} words={cursor}");
        }
