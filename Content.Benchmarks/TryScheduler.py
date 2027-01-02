from pathlib import Path
source = Path('RobustToolbox/Robust.Server/GameStates/PvsSystem.NativeCutover.cs')
s = source.read_text()
def change(a,b):
    global s
    assert s.count(a)==1,(a,s.count(a))
    s=s.replace(a,b)
ts='System.Diagnostics.Stopwatch.GetTimestamp()'
change('    private unsafe bool PlanNativeSessionDirect(PvsSession[] sessions, int si)\n    {','''    public static bool BenchDynamic = false;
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
            if (BenchDynamic)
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
source.write_text(s)
