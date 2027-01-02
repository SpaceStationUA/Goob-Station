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
            if (BenchVariant != 0)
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
change('            // Phase 3: assign states / assemble wire streams and finalize GameStates.',
'''            BenchBuildTime += '''+ts+''' - benchBuildStart;
            BenchTasks += taskCount;
            // Phase 3: assign states / assemble wire streams and finalize GameStates.''')

change('    public static long BenchWireBuilt = 0;', '''    public static long BenchWireBuilt = 0;
    public static long BenchLimit = 0;''')
change('        var parallelSessions = opts.MaxDegreeOfParallelism > 1 && sessions.Length >= 4;', '''        if (BenchVariant >= 2)
            opts.MaxDegreeOfParallelism = Math.Min(opts.MaxDegreeOfParallelism, BenchVariant == 2 ? 3 : 2);
        BenchLimit += opts.MaxDegreeOfParallelism;
        var parallelSessions = opts.MaxDegreeOfParallelism > 1 && sessions.Length >= 4;''')
source.write_text(s)
p=source.with_name('PvsSystem.Send.cs')
s=p.read_text()
change('PvsThreadResources resource, GameTick sendTick)', 'PvsThreadResources resource, GameTick sendTick, int index)')
change('_pvs.SendSessionState(data, resource, _pvs._sendTick);','_pvs.SendSessionState(data, resource, _pvs._sendTick, index);')
change('''            // Always "ack" dummy sessions.
            data.RequestedFull = false;
            lock (data)
            {
                data.LastReceivedAck = sendTick;
            }''','''            // Always "ack" dummy sessions.
            var delay = data.ForceSendReliably ? 0u : (uint)(index % 8);
            System.Threading.Interlocked.Add(ref BenchWireBuilt, delay);
            var ack = sendTick.Value > delay ? sendTick - delay : GameTick.Zero;
            data.RequestedFull = false;
            lock (data)
            {
                if (data.LastReceivedAck >= ack)
                    return;
                data.LastReceivedAck = ack;
            }''')
p.write_text(s)
