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
change('            _nativeCutoverTicks++;','            BenchVisible += visibleCount;\n            _nativeCutoverTicks++;')
change('    public static long BenchWireBuilt = 0;', """    public static long BenchWireBuilt = 0;
    public static long BenchLimit = 0;
    private ulong[] _priority = Array.Empty<ulong>();""")
change("""            var failed = 0;
            // Pirate: views vary in cost.""","""            var planStart = """+ts+""";
            var failed = 0;
            var ordered = (BenchVariant & 1) != 0;
            if (ordered)
            {
                if (_priority.Length < sessions.Length)
                    _priority = new ulong[sessions.Length];
                for (var si = 0; si < sessions.Length; si++)
                {
                    var previousCount = sessions[si].LastSent?.PreviouslySent.Count ?? 0;
                    _priority[si] = ((ulong)(int.MaxValue - previousCount) << 32) | (uint)si;
                }
                Array.Sort(_priority, 0, sessions.Length);
                BenchLimit += sessions.Length;
            }
            // Pirate: views vary in cost.""")
change("                    if (!PlanNativeSessionDirect(sessions, si))","                    if (!PlanNativeSessionDirect(sessions, ordered ? unchecked((int)_priority[si]) : si))")
change("            return failed == 0;","""            BenchPlan += """+ts+""" - planStart;
            BenchCalls += sessions.Length;
            return failed == 0;""")
change("""                    Parallel.For(0, sessions.Length, opts, FinalizeNativeSession);""","""                    var startFinish = """+ts+""";
                    if ((BenchVariant & 2) == 0)
                        Parallel.For(0, sessions.Length, opts, FinalizeNativeSession);
                    else
                    {
                        var cursor = -1;
                        Parallel.For(0, Math.Min(sessions.Length, opts.MaxDegreeOfParallelism), opts, _ =>
                        {
                            int si;
                            while ((si = Interlocked.Increment(ref cursor)) < sessions.Length)
                                FinalizeNativeSession(si);
                        });
                        BenchTasks += sessions.Length;
                    }
                    BenchBuildTime += """+ts+""" - startFinish;""")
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
