# SPDX-License-Identifier: AGPL-3.0-or-later
import os,shutil,sys,textwrap
from pathlib import Path
core=Path("Tools/native/atmos-core")
grad=Path('Content.Server/Atmos/EntitySystems/AtmosphereSystem.Native.cs')
fast="global::Robust.Shared.GameObjects.RunnerProbe.FastGas"
if __name__ == "__main__":
    for variant in ('equal','adj','both'):
        work=Path(os.environ["RUNNER_TEMP"])/variant
        shutil.copytree(core,work)
        p=work/"solver.blood"
        s=p.read_text()
        if variant in ('equal','both'):
            mark="        let delta = (rv - sv) / denom"
            assert s.count(mark)==1
            s=s.replace(mark,"""        // Pirate: equal concentrations cannot reach the positive gas transfer threshold.
        if rv == sv {
            continue
        }
"""+mark)
        if variant in ('adj','both'):
            a=s.index('    for i in 0..tc.to_u64() * 4u64 {',s.index("fn validate_linda_indices"))
            b=s.index('    if a.excited_groups',a)
            s=s[:a]+"""    // Pirate: neighbors without an active row keep four all-ones sentinels.
    for i in 0..tc.to_u64() {
        let off = i * 4u64
        let north = adj_slots.read_at(off)
        let south = adj_slots.read_at(off + 1u64)
        let east = adj_slots.read_at(off + 2u64)
        let west = adj_slots.read_at(off + 3u64)
        if (north & south & east & west) == INVALID_SLOT {
            continue
        }
        if (north != INVALID_SLOT && north >= tc) || (south != INVALID_SLOT && south >= tc) || (east != INVALID_SLOT && east >= tc) || (west != INVALID_SLOT && west >= tc) {
            return false
        }
    }
"""+s[b:]
        p.write_text(s)
    s=grad.read_text()
    s=s.replace('using System.IO;', 'using System.IO;\nusing System.Runtime.Intrinsics;')
    def rewrite(old,new,occ=1):
        global s
        import re
        matches=list(re.finditer(r"(?m)^([ ]*)"+r"\n\1".join(map(re.escape,old.splitlines())),s))
        assert len(matches)==occ,(old,len(matches),occ)
        for m in reversed(matches):
            pad=m.group(1)
            z=textwrap.indent("if ("+fast+")\n{\n"+textwrap.indent(new,"    ")+"\n}\nelse\n{\n"+textwrap.indent(old,"    ")+"\n}",pad)
            s=s[:m.start()]+z+s[m.end():]
    loop="for (var g = 0; g < AtmosSoAFlags.GasStride; g++)\n"
    for live,targ,buf,count in [('air','m','Moles',2),('arch','am','ArchivedMoles',1)]:
        head=f"var {targ} = {live}.Moles;\n"+loop
        span=f"buf.{buf}.AsSpan(mBase, AtmosSoAFlags.GasStride)"
        rewrite(head+f"    buf.{buf}[mBase + g] = {targ}[g];", f"{live}.Moles.AsSpan(0, AtmosSoAFlags.GasStride).CopyTo({span});",count)
        rewrite(head+f"    {targ}[g] = buf.{buf}[mBase + g];", f"{span}.CopyTo({live}.Moles);",count)
    rewrite(loop+"    buf.ArchivedMoles[mBase + g] = 0f;", "buf.ArchivedMoles.AsSpan(mBase, AtmosSoAFlags.GasStride).Clear();")
    rewrite(loop+"{\n    buf.Moles[mBase + g] = 0f;\n    buf.ArchivedMoles[mBase + g] = 0f;\n}", "buf.Moles.AsSpan(mBase, AtmosSoAFlags.GasStride).Clear();\nbuf.ArchivedMoles.AsSpan(mBase, AtmosSoAFlags.GasStride).Clear();")
    marker="        foreach (var amount in moles.AsSpan(slot * AtmosSoAFlags.GasStride, AtmosSoAFlags.GasStride))"
    assert s.count(marker)==1
    s=s.replace(marker, """        if (FAST && Vector256.IsHardwareAccelerated && AtmosSoAFlags.GasStride % Vector256<float>.Count == 0)
        {
            var row = moles.AsSpan(slot * AtmosSoAFlags.GasStride, AtmosSoAFlags.GasStride);
            foreach (var v in MemoryMarshal.Cast<float, Vector256<float>>(row))
            {
                if (!Vector256.GreaterThanOrEqualAll(v, Vector256<float>.Zero) ||
                    !Vector256.LessThanOrEqualAll(v, Vector256.Create(float.MaxValue)))
                    return false;
            }
            return true;
        }
""".replace("FAST",fast)+marker)
    marker="    private bool ProcessActiveTilesNative("
    assert s.count(marker)==1
    s=s.replace(marker,Path('Content.Benchmarks/capture.txt').read_text()+marker)
    mark='            args.Flags |= AtmosSoAFlags.TickLindaActivations;'
    assert s.count(mark)==1
    s=s.replace(mark,mark+"""
            if (_nativeLindaRuns % 31 == 0 && Environment.GetEnvironmentVariable("LINDA_CAPTURE") is { Length: > 0 } file)
                CaptureLindaBatch(file, buf, args);""")
    grad.write_text(s)
