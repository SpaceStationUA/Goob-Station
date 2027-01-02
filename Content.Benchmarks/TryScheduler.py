from pathlib import Path
source = Path('RobustToolbox/Robust.Shared/Threading/ParallelManager.cs')
s = source.read_text()
def change(a, b):
    global s
    assert s.count(a) == 1, a
    s = s.replace(a,b)
change('    public static readonly ManualResetEventSlim DummyResetEvent', '''    public static bool BenchParticipate = false;
    public static long BenchNowCalls = 0;
    public static long BenchNowTime = 0;
    public static long BenchBatches = 0;
    public static readonly ManualResetEventSlim DummyResetEvent''')
change('''        var tracker = InternalProcess(job, amount);
        tracker.Event.WaitHandle.WaitOne();
        _trackerPool.Return(tracker);''', '''        var when = System.Diagnostics.Stopwatch.GetTimestamp();
        var tracker = InternalProcess(job, amount, BenchParticipate);
        tracker.Event.WaitHandle.WaitOne();
        _trackerPool.Return(tracker);
        Interlocked.Add(ref BenchNowTime, System.Diagnostics.Stopwatch.GetTimestamp() - when);
        Interlocked.Increment(ref BenchNowCalls);
        Interlocked.Add(ref BenchBatches, (int) MathF.Ceiling(batches));''')
change('private ParallelTracker InternalProcess(IParallelRangeRobustJob job, int amount)', 'private ParallelTracker InternalProcess(IParallelRangeRobustJob job, int amount, bool inlineFirst = false)')
change('for (var i = 0; i < batches; i++)', 'for (var i = inlineFirst ? 1 : 0; i < batches; i++)')
change('''        return tracker;
    }

    #region Jobs''', '''        if (inlineFirst)
            GetParallelJob(job, 0, Math.Min(batchSize, amount), tracker).Execute();

        return tracker;
    }

    #region Jobs''')
source.write_text(s)
