from pathlib import Path
root=Path('RobustToolbox/Robust.Server/GameStates')
def modify(name,ops):
    p=root/('PvsSystem'+name+'.cs')
    s=p.read_text()
    for a,b in ops:
        assert s.count(a)==1,(name,a,s.count(a))
        s=s.replace(a,b)
    p.write_text(s)
ts='System.Diagnostics.Stopwatch.GetTimestamp()'
modify('.Send', [
('    private void SendStates()', '''    public static int BenchVariant = 0;
    public static long BenchSendQueue = 0;
    public static long BenchSendWait = 0;
    public static long BenchLeaveQueue = 0;
    public static long BenchLeaveWait = 0;
    public static long BenchSendGroups = 0;
    public static long BenchLeaveGroups = 0;
    public static long BenchAcks = 0;
    public static long BenchAckWait = 0;
    public static long BenchParallelPlans = 0;
    private void SendStates()'''),
('        public int BatchSize => 1;', '        public int BatchSize => (BenchVariant & 1) != 0 ? 4 : 1;'),
('            _sendTask = _parallelManager.Process(_sendJob, _sendJob.Count);', '''            var startBench = '''+ts+''';
            _sendTask = _parallelManager.Process(_sendJob, _sendJob.Count);
            BenchSendQueue += '''+ts+''' - startBench;
            BenchSendGroups += (_sendJob.Count + _sendJob.BatchSize - 1) / _sendJob.BatchSize;''')])
modify('.Leave', [
('        public int BatchSize => 2;', '        public int BatchSize => (BenchVariant & 2) != 0 ? 4 : 2;'),
('            _leaveTask = _parallelMgr.Process(_leaveJob, _leaveJob.Count);','''            var startBench = '''+ts+''';
            _leaveTask = _parallelMgr.Process(_leaveJob, _leaveJob.Count);
            BenchLeaveQueue += '''+ts+''' - startBench;
            BenchLeaveGroups += (_leaveJob.Count + _leaveJob.BatchSize - 1) / _leaveJob.BatchSize;''')])
modify('.Ack',[
('        public int BatchSize => 2;\n        private PvsSystem _pvs = _pvs;\n        public int Count => _pvs._toAck.Count;',
 '''        public int BatchSize => (BenchVariant & 2) != 0 ? 4 : 2;
        private PvsSystem _pvs = _pvs;
        public int Count => _pvs._toAck.Count;'''),
('        return _parallelManager.Process(_ackJob, _ackJob.Count);','''        BenchAcks += (_ackJob.Count + _ackJob.BatchSize - 1) / _ackJob.BatchSize;
        return _parallelManager.Process(_ackJob, _ackJob.Count);''')])
modify('',[
('        _sendTask?.WaitOne();','''        var tSend = '''+ts+''';
        _sendTask?.WaitOne();
        BenchSendWait += '''+ts+''' - tSend;'''),
('        _leaveTask?.WaitOne();','''        var tLeave = '''+ts+''';
        _leaveTask?.WaitOne();
        BenchLeaveWait += '''+ts+''' - tLeave;'''),
('        ackJob?.WaitOne();','''        var tAck = '''+ts+''';
        ackJob?.WaitOne();
        BenchAckWait += '''+ts+''' - tAck;''')])
modify('.NativeCutover', [('            _nativeCutoverTicks++;','''            if (parallelSessions)
                BenchParallelPlans += sessions.Length;
            _nativeCutoverTicks++;''')])
