        [StructLayout(LayoutKind.Sequential)]
        private struct CpuTime
        {
            public long Sec;
            public long Nano;
        }

        [DllImport("libc", EntryPoint = "clock_gettime")]
        private static extern int ReadCpuTime(int clock, out CpuTime value);
        private static long CpuNanos(int clock)
        {
            if (ReadCpuTime(clock, out var t) != 0)
                throw new InvalidOperationException("clock_gettime failed");
            return t.Sec * 1_000_000_000L + t.Nano;
        }
        private long _lastCpu, _lastMain, _lastAlloc;
        private double[] _latestWall = Array.Empty<double>();

        private void RunIslands(NativeCompareCounters counters, IRobustRandom rng)
        {
            var check = int.TryParse(Environment.GetEnvironmentVariable("VERIFY_MODE"), out var verifyMode);
            var cpus = Environment.ProcessorCount;
            var rounds = int.Parse(Environment.GetEnvironmentVariable("ISLAND_ROUNDS") ?? "8");
            var workers = check ? 1 : 6;
            SharedPhysicsSystem.PirateClock = () => CpuNanos(3);
            foreach (var spec in new[]
            {
                new ConfigSpec(1, "20 Hz", 20, workers, 1f/20f, 1),
                new ConfigSpec(2, "30 Hz", 30, workers, 1f/30f, 1),
                new ConfigSpec(3, "45 Hz", 45, workers, 1f/45f, 1)
            })
            {
                ConfigureThreads(spec.Threads, spec.TickRate);
                ValidateConfig(spec.Threads, 1, spec.TickRate);
                Console.WriteLine($"IslandSetup hz={spec.TickRate} min={TargetMinTickrate} steps={_harness.GetSubsteps()} cores={cpus} requested={workers} parallel={_parallel.ParallelProcessCount}");
                if (check)
                {
                    SharedPhysicsSystem.PirateIslandMode = verifyMode;
                    foreach (var mode in new [] { 0, 1, 2 })
                    {
                        using var w = new BinaryWriter(File.Create($"{Environment.GetEnvironmentVariable("RECORD_DIR")}/scene.{verifyMode}.{spec.TickRate}.{mode}"));
                        SharedPhysicsSystem.PirateWriter = w;
                        SharedPhysicsSystem.PirateTotalBodies = SharedPhysicsSystem.PirateLone = SharedPhysicsSystem.PirateMulti = 0;
                        SharedPhysicsSystem.PirateJoints = SharedPhysicsSystem.PirateContacts = 0;
                        rng.SetSeed(DefaultSeed);
                        MeasureNativePhases(spec, (mode,mode), counters);
                        counters.AssertBackend(spec.Label,mode,mode);
                        SharedPhysicsSystem.PirateWriter = null;
                        Console.WriteLine($"ISLAND_CHECK variant={verifyMode} hz={spec.TickRate} mode={mode} bodies={SharedPhysicsSystem.PirateTotalBodies} lone={SharedPhysicsSystem.PirateLone} multi={SharedPhysicsSystem.PirateMulti} joints={SharedPhysicsSystem.PirateJoints} contacts={SharedPhysicsSystem.PirateContacts}");
                    }
                    continue;
                }
                foreach (var id in new[] { 0, 1, 2, 3 })
                {
                    SharedPhysicsSystem.PirateIslandMode = id;
                    using var writer = new BinaryWriter(Stream.Null);
                    SharedPhysicsSystem.PirateWriter = writer;
                    rng.SetSeed(DefaultSeed);
                    MeasureNativePhases(spec,(1,1),counters);
                    counters.AssertBackend(spec.Label,1,1);
                    SharedPhysicsSystem.PirateWriter = null;
                }
                for (var step = -1; step < rounds; step++)
                {
                    for (var k=0;k<4;k++)
                    {
                        var id=(step + 4 + (((step & 4) != 0) ? 3-k : k))%4;
                        SharedPhysicsSystem.PirateIslandMode = id;
                        rng.SetSeed(DefaultSeed);
                        var run = MeasureNativePhases(spec,(2,2),counters);
                        counters.AssertBackend(spec.Label,2,2);
                        var wall = new BenchStats("Wall",_latestWall,0);
                        var scale=1000.0 * _measureTicks;
                        Console.WriteLine($"ISLAND_BENCH hz={spec.TickRate} round={step} k={k} id={id} " +
                            $"build={SharedPhysicsSystem.PirateBuild/scale:F3} cleanup={SharedPhysicsSystem.PirateReturn/scale:F3} " +
                            $"cpu={_lastCpu/scale:F3} main={_lastMain/scale:F3} alloc={_lastAlloc/(double)_measureTicks:F0} " +
                            $"wall={wall.Mean:F3} p50={wall.P50:F3} p95={wall.P95:F3} solve={run.PhaseStats[3].Mean:F3} " +
                            $"broad={run.PhaseStats[1].Mean:F3} collide={run.PhaseStats[2].Mean:F3} awake={run.AwakeAvg:F1} contacts={run.ContactAvg:F1} " +
                            $"queries={counters.GetBpLong("NativeContactQueries")} islands={counters.GetSolverLong("NativeIslands")}");
                    }
                }
            }
        }
