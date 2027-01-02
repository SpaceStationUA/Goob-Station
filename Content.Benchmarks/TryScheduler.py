from pathlib import Path
source = Path('RobustToolbox/Robust.Server/GameStates/PvsSystem.NativeCutover.cs')
s = source.read_text()
def change(a,b):
    global s
    assert s.count(a)==1,(a,s.count(a))
    s=s.replace(a,b)
ts='System.Diagnostics.Stopwatch.GetTimestamp()'
change('    private unsafe bool PlanNativeSessionDirect(PvsSession[] sessions, int si)\n    {','''    public static int BenchVariant = 0;
    public static long BenchBuildTime = 0;
    public static long BenchTasks = 0;
    public static long BenchWireBuilt = 0;
    public static long BenchCalls = 0;
    public static long BenchPlan = 0;
    public static long BenchNative = 0;
    public static long BenchParse = 0;
    public static long BenchVisible = 0;
    private unsafe bool PlanNativeSessionDirect(PvsSession[] sessions, int si)
    {
        var startBenchNative = '''+ts+';')
change('            return ParseNativeDirectOutput(outBuf, written, si, 1);',
'''            var parseBegin = '''+ts+''';
            var ok = ParseNativeDirectOutput(outBuf, written, si, 1);
            var parseEnd = '''+ts+''';
            Interlocked.Add(ref BenchNative, parseBegin - startBenchNative);
            Interlocked.Add(ref BenchParse, parseEnd - parseBegin);
            return ok;''')
change('''            var failed = 0;
            Parallel.For(0, sessions.Length, opts, si =>
            {
                if (!PlanNativeSessionDirect(sessions, si))
                    Interlocked.Exchange(ref failed, 1);
            });
            return failed == 0;''',
'''            var failed = 0;
            var startBenchPlan = '''+ts+''';
            if ((BenchVariant & 1) != 0)
            {
                var cursor = -1;
                Parallel.For(0, Math.Min(sessions.Length, opts.MaxDegreeOfParallelism), opts, _ =>
                {
                    int si;
                    while ((si = Interlocked.Increment(ref cursor)) < sessions.Length)
                    {
                        if (!PlanNativeSessionDirect(sessions, si))
                            Interlocked.Exchange(ref failed, 1);
                    }
                });
            }
            else
            {
                Parallel.For(0, sessions.Length, opts, si =>
                {
                    if (!PlanNativeSessionDirect(sessions, si))
                        Interlocked.Exchange(ref failed, 1);
                });
            }
            BenchPlan += '''+ts+''' - startBenchPlan;
            BenchCalls += sessions.Length;
            return failed == 0;''')
change('            _nativeCutoverTicks++;','            BenchVisible += visibleCount;\n            _nativeCutoverTicks++;')
change('''            var parallelTasks = opts.MaxDegreeOfParallelism > 1 && taskCount >= 32;''',
'''            var benchBuildStart = '''+ts+''';
            var parallelTasks = opts.MaxDegreeOfParallelism > 1 && taskCount >= 32;''')
change('''                if (parallelTasks)
                {
                    Parallel.For<NativeWireWorker>(''',
'''                if (parallelTasks && (BenchVariant & 2) != 0)
                {
                    const int stepSize = 8;
                    var cursor = 0;
                    Parallel.For(0, opts.MaxDegreeOfParallelism, opts, _ =>
                    {
                        var worker = AcquireNativeWireWorker();
                        try
                        {
                            while (true)
                            {
                                var start = Interlocked.Add(ref cursor, stepSize) - stepSize;
                                if (start >= taskCount)
                                    break;
                                var end = Math.Min(taskCount, start + stepSize);
                                for (var ti = start; ti < end; ti++)
                                    BuildNativeStateTaskWithWire(ti, worker);
                            }
                        }
                        finally
                        {
                            ReleaseNativeWireWorker(worker);
                        }
                    });
                    BenchWireBuilt += taskCount;
                }
                else if (parallelTasks)
                {
                    Parallel.For<NativeWireWorker>(''')
change('            // Phase 3: assign states / assemble wire streams and finalize GameStates.',
'''            BenchBuildTime += '''+ts+''' - benchBuildStart;
            BenchTasks += taskCount;
            // Phase 3: assign states / assemble wire streams and finalize GameStates.''')
source.write_text(s)
