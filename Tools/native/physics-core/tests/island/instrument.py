from pathlib import Path
import subprocess
root=Path("RobustToolbox")
trace=Path(__file__).resolve().parent
shared=root/'Robust.Shared/Physics/Systems/SharedPhysicsSystem.Island.cs'
server=root/'Robust.Server/GameObjects/EntitySystems/PhysicsSystem.Native.cs'
initial=shared.read_text()
server_initial=server.read_text()
def apply(file):
    subprocess.run(['git','apply','--unidiff-zero',trace/file],check=True,cwd=root)
apply("index.patch")
index=shared.read_text()
apply("return.patch")
both=shared.read_text()
apply("extra.patch")
extra=shared.read_text()
server_final=server.read_text()
def method(s,signature):
    start=s.index('    '+signature)
    end=s.index('\n    }',start)+6
    return s[start:end]
def rewrite(s, signature, args, bodies):
    name=signature.split('(')[0].split()[-1]
    orig=method(s,signature)
    header=orig[:orig.index('\n    {')]
    pieces=[header+'''
    {
        switch (PirateIslandMode)
        {
''']
    for i,body in enumerate(bodies):
        if body: pieces.append(f'            case {i}: {name}{i}({args}); break;\n')
    pieces.append('            default: throw new InvalidOperationException();\n        }\n    }')
    for i,body in enumerate(bodies):
        pieces.append('\n\n'+body.replace(name+'(',name+str(i)+'(',1).replace('protected virtual void Cleanup','private void Cleanup'))
    return s.replace(orig,''.join(pieces))
build='private void BuildIslands('
ret='private void ReturnIsland('
cleanup='protected virtual void Cleanup('
def reordered(src):
    return src.replace('IsLoneBody(', 'IsLoneBodyContactsFirst(')
s=initial
helpers='    [MethodImpl(MethodImplOptions.AggressiveInlining)]\n'+method(extra,'private static void StoreIslandIndex(')+'\n\n'+reordered(method(extra,'private bool IsLoneBody('))
s=s.replace('    private void BuildIslands(',helpers+'\n\n    private void BuildIslands(')
s=rewrite(s,build,'prediction',[method(both,build),method(extra,build),reordered(method(both,build)),reordered(method(extra,build)),method(initial,build)])
s=rewrite(s,ret,'in island',[method(both,ret)]*4+[method(initial,ret)])
s=rewrite(s,cleanup,'frameTime',[method(both,cleanup)]*4+[method(initial,cleanup)])
s=s.replace('if (body.BodyType != BodyType.Static && body.IslandFastId == islandIndex)','if (body.IslandFastId == islandIndex && (PirateIslandMode != 4 || body.BodyType != BodyType.Static))')
solve=method(s,'private void Solve(')
new=solve.replace('            BuildIslands(prediction);','''            var start = PirateClock();
            BuildIslands(prediction);
            PirateBuild += PirateClock()-start;
            if (PirateWriter != null)
                PirateCheck(false);''')
new=new.replace('        foreach (var island in _islands)','''        if (PirateWriter != null)
            PirateCheck(true);
        var startReturn = PirateClock();
        foreach (var island in _islands)''')
new=new.replace('        Cleanup(frameTime);','''        Cleanup(frameTime);
        PirateReturn += PirateClock()-startReturn;
        if (PirateWriter != null)
            PirateCleared();''')
s=s.replace(solve,(trace/'profile.cs.inc').read_text()+new)
shared.write_text(s)
pack='private bool PackIslandRange('
a=method(server_initial,pack)
b=method(server_final,pack)
dispatch='''    private bool PackIslandRange(int startIndex, int endIndex, bool validateInputs)
    {
        return PirateIslandMode == 4
            ? PackIslandRangeBaseline(startIndex, endIndex, validateInputs)
            : PackIslandRangeIndexed(startIndex, endIndex, validateInputs);
    }

'''
server.write_text(server_final.replace(b,dispatch+a.replace('PackIslandRange(', 'PackIslandRangeBaseline(',1)+'\n\n'+b.replace('PackIslandRange(', 'PackIslandRangeIndexed(',1)))
