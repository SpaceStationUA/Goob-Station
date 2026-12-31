from pathlib import Path
p=Path('RobustToolbox/Robust.Shared.IntegrationTests/Physics/Collision_Test.cs')
s=p.read_text()
a=s.index('    [Test]\n    public void StaticBodiesSharedBySeveralIslands()')
b=s.index('\n    }',a)+6
blood=s[a:b].replace('    [Test]\n    public void StaticBodiesSharedBySeveralIslands()', '''    [TestCase(1)]
    [TestCase(2)]
    public void StaticBodiesSharedBySeveralIslands_Blood(int backend)''')
blood=blood.replace('        var entities =', '''        var config = sim.Resolve<Robust.Shared.Configuration.IConfigurationManager>();
        config.SetCVar(Robust.Server.Physics.PhysicsNativeCVars.SolverNative, backend);
        config.SetCVar(Robust.Server.Physics.PhysicsNativeCVars.BroadphaseNative, backend);
        var entities =''')
blood=blood[:-6]+'''
        var solver = (Robust.Server.GameObjects.PhysicsSystem) physics;
        Assert.That(solver.NativeIslands, Is.GreaterThanOrEqualTo(8));
        Assert.That(solver.Fallbacks, Is.Zero);
        Assert.That(solver.ShadowMismatches, Is.Zero);
    }'''
p.write_text(s[:b]+'\n\n'+blood+s[b:])
