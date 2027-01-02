from pathlib import Path
def modify(file,changes,branch=None):
    p=Path('RobustToolbox')/file
    s=p.read_text()
    i=0 if not branch else s.index(branch)
    prefix,s=s[:i],s[i:]
    for before,after in changes:
        assert s.count(before)==1,(file,before,s.count(before))
        s=s.replace(before,after)
    p.write_text(prefix+s)
cl='global::Robust.Shared.GameObjects.EntitySystemManager'
modify('Robust.Shared/GameObjects/EntitySystemManager.cs',[
('                        ProfileName = profileName,','''                        ProfileName = profileName,
                        BenchSlot = profileName switch {
                            "PhysicsSystem" => 1,
                            "AtmosphereSystem" => 2,
                            "PowerNetSystem" => 3,
                            "MetabolizerSystem" => 4,
                            "RespiratorSystem" or "StomachSystem" or "ThermalRegulatorSystem" or "BloodstreamSystem" or "BrainOxygenSystem" => 5,
                            "PassiveDamageSystem" or "PainSystem" or "WoundSystem" => 6,
                            "AtmosAlertsComputerSystem" or "BatterySystem" or "BatteryInterfaceSystem" or "ESScreenshakeSystem" or "EmitSoundSystem" or "XATMagnetSystem" => 7,
                            "GasTileOverlaySystem" or "GasTileOverlayManager" => 8,
                            _ => 0
                        },'''),
('        private struct UpdateReg\n        {','''        public static readonly long[] BenchParts = new long[26];
        public static long BenchNow() => Stopwatch.GetTimestamp();
        public static void BenchStamp(ref long start, int slot)
        {
            var end=Stopwatch.GetTimestamp();
            BenchParts[slot] += end - start;
            start=end;
        }

        private struct UpdateReg
        {
            public int BenchSlot;'''),
('                        updReg.System.Update(frameTime);','''                        var stage = updReg.BenchSlot == 0 ? 0 : Stopwatch.GetTimestamp();
                        updReg.System.Update(frameTime);
                        if (updReg.BenchSlot != 0)
                            BenchParts[updReg.BenchSlot] += Stopwatch.GetTimestamp() - stage;''')])
def start(): return f'var stampPerf = {cl}.BenchNow();'
def stamp(i):return f'{cl}.BenchStamp(ref stampPerf, {i});'
modify('Robust.Server/BaseServer.cs',[
('            ServerCurTick.Set(_time.CurTick.Value);','            '+start()+'\n            ServerCurTick.Set(_time.CurTick.Value);'),
('            _entityManager.TickUpdate(frameEventArgs.DeltaSeconds, noPredictions: false, TickUsage);','            '+stamp(9)+'\n            _entityManager.TickUpdate(frameEventArgs.DeltaSeconds, noPredictions: false, TickUsage);\n            '+stamp(10)),
('                _stateManager.SendGameStateUpdate();','                '+stamp(11)+'\n                _stateManager.SendGameStateUpdate();\n                '+stamp(12))])
modify('Robust.Server/GameStates/PvsSystem.cs',[
('        ProcessDisconnections();','        '+start()+'\n        ProcessDisconnections();'),
('        BeforeSerializeStates();','        BeforeSerializeStates();\n        '+stamp(13)),
('        SerializeStates();','        SerializeStates();\n        '+stamp(14)),
('        SendStates();','        SendStates();\n        '+stamp(15)),
('        ProcessLeavePvs();','        ProcessLeavePvs();\n        '+stamp(16))
], '    internal void SendGameStates(')
modify('Robust.Server/GameStates/PvsSystem.Serialize.cs',[
('            SerializeState(-1);','            '+start()+'\n            SerializeState(-1);\n            '+stamp(17))])
stages=['PrepareNativeDirectPacks(sessions, parallelSessions);','if (!NativePlanStatesDirect(sessions, parallelSessions, opts))','// Phase 2:', 'var parallelTasks =', '_nativeUseWireThisTick = useNativeWire;', 'committing = true;', '_nativeCutoverTicks++;']
markers=[('        var sessions = _sessions;','        '+start()+'\n        var sessions = _sessions;')]
for idx,s in enumerate(stages):
    add=stamp(18+idx)
    if idx==6:add+=f' {cl}.BenchParts[25] += taskCount; {cl}.BenchParts[0] += visibleCount;'
    markers.append(('            '+s,'            '+add+'\n            '+s))
modify('Robust.Server/GameStates/PvsSystem.NativeCutover.cs',markers,'    private bool SerializeStatesNative()')
