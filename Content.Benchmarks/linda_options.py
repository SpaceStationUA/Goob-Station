# SPDX-License-Identifier: AGPL-3.0-or-later
import os
import shutil
from pathlib import Path

def variant_source(s, variant):
    if variant in ("equal", "both"):
        mark = "        let delta = (rv - sv) / denom"
        assert s.count(mark) == 1
        s = s.replace(mark, """        // Pirate: equal concentrations cannot reach the positive gas transfer threshold.
        if rv == sv {
            continue
        }
""" + mark)
    if variant in ("defer", "both"):
        start = s.index("    let moles_sum = 0.0f32", s.index("fn compare_exchange("))
        loop = s.index("    for g in 0..GAS_COUNT.to_u64() {", start)
        end = s.index("        moles_sum = moles_sum + gm", loop)
        ret = s.index("            return -1i32", end)
        s = s[:start] + s[loop:end] + """    }
    // Pirate: only a temperature-driven exchange needs the total. Keep the original gas order.
    let temp_delta = f32_abs(arch_temp.read_at(s1) - arch_temp.read_at(s2))
    if temp_delta > MIN_TEMP_DELTA_TO_SUSPEND {
        let moles_sum = 0.0f32
        for g in 0..GAS_COUNT.to_u64() {
            moles_sum = moles_sum + arch_moles.read_at(b1 + g)
        }
        if moles_sum > MIN_MOLES_DELTA_TO_MOVE {
""" + s[ret:]
    return s

if __name__ == "__main__":
    for variant in ("equal", "defer", "both"):
        work = Path(os.environ["RUNNER_TEMP"]) / variant
        shutil.copytree(Path("Tools/native/atmos-core"), work)
        p = work / "solver.blood"
        p.write_text(variant_source(p.read_text(), variant))
    grad = Path("Content.Server/Atmos/EntitySystems/AtmosphereSystem.Native.cs")
    s = grad.read_text()
    marker = "    private bool ProcessActiveTilesNative("
    assert s.count(marker) == 1
    s = s.replace(marker, Path('Content.Benchmarks/capture.txt').read_text()+marker)
    mark = '            args.Flags |= AtmosSoAFlags.TickLindaActivations;'
    assert s.count(mark) == 1
    s = s.replace(mark, mark + """
            if (_nativeLindaRuns % 19 == 0 && Environment.GetEnvironmentVariable("LINDA_CAPTURE") is { Length: > 0 } file)
                CaptureLindaBatch(file, buf, args);""")
    grad.write_text(s)
