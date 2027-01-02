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
change('    private unsafe bool NativePlanStatesDirect(PvsSession[] sessions, bool parallelDirect, ParallelOptions opts)', '''    private PlanWork? _benchJob;
    private sealed class PlanWork(PvsSystem owner) : IParallelBulkRobustJob
    {
        public int BatchSize => 1;
        public int MinimumBatchParallel => 1;
        private int _cursor;
        private int _failed;
        private ExceptionDispatchInfo? _exception;
        public bool Run(int workers)
        {
            _failed = 0;
            _cursor = -1;
            owner._parallelManager.ProcessNow(this, Math.Min(owner._sessions.Length, workers));
            var failure = _exception;
            _exception = null;
            failure?.Throw();
            return _failed == 0;
        }
        public void ExecuteRange(int startIndex, int endIndex)
        {
            try
            {
                var sessions = owner._sessions;
                int si;
                while ((si = Interlocked.Increment(ref _cursor)) < sessions.Length)
                    if (!owner.PlanNativeSessionDirect(sessions, si))
                        Interlocked.Exchange(ref _failed, 1);
            }
            catch (Exception e)
            {
                Interlocked.CompareExchange(ref _exception, ExceptionDispatchInfo.Capture(e), null);
            }
        }
    }

    private unsafe bool NativePlanStatesDirect(PvsSession[] sessions, bool parallelDirect, ParallelOptions opts)''')
a=s.index('            var failed = 0;',s.index('    private unsafe bool NativePlanStatesDirect('))
b=s.index('            return failed == 0;',a)
s=s[:a]+'''            var startBenchPlan = '''+ts+''';
            BenchCalls += sessions.Length;
            if ((BenchVariant & 1) != 0)
            {
                _benchJob ??= new PlanWork(this);
                var ok = _benchJob.Run(opts.MaxDegreeOfParallelism);
                BenchPlan += '''+ts+''' - startBenchPlan;
                return ok;
            }
'''+s[a:b]+'''            BenchPlan += '''+ts+''' - startBenchPlan;
'''+s[b:]
change('        public void Run(int sessions, int workers)\n        {', '''        private bool _withReplay;
        public void Run(int sessions, int workers)
        {
            _withReplay = (BenchVariant & 2) != 0 && owner._replay.IsRecording;
            if (_withReplay)
                workers--;''')
change('            owner._parallelManager.ProcessNow(this, sessions);','            owner._parallelManager.ProcessNow(this, _withReplay ? sessions + BatchSize : sessions);')
change('''                for (var si = startIndex; si < endIndex; si++)
                    owner.CommitNativeVisibility(si);''','''                if (_withReplay)
                {
                    if (startIndex == 0)
                    {
                        owner.SerializeState(-1);
                        return;
                    }
                    startIndex -= BatchSize;
                    endIndex -= BatchSize;
                }
                for (var si = startIndex; si < endIndex; si++)
                    owner.CommitNativeVisibility(si);''')
change('''            committing = true;''', '''            committing = true;
            var startHistory = '''+ts+''';
            var pairedReplay = false;''')
change('''                _nativeVisibilityJob.Run(sessions.Length, opts.MaxDegreeOfParallelism);''','''                pairedReplay = (BenchVariant & 2) != 0 && _replay.IsRecording;
                _nativeVisibilityJob.Run(sessions.Length, opts.MaxDegreeOfParallelism);''')
change('            _nativeCutoverTicks++;','''            if (pairedReplay)
                BenchWireBuilt++;
            else
                SerializeState(-1);
            BenchBuildTime += '''+ts+''' - startHistory;
            BenchVisible += visibleCount;
            BenchTasks++;
            _nativeCutoverTicks++;''')
source.write_text(s)
p=source.with_name('PvsSystem.Serialize.cs')
s=p.read_text()
change('            SerializeState(-1);','            // Replay has completed before leaving the successful cutover.')
p.write_text(s)
