# SPDX-License-Identifier: AGPL-3.0-or-later
"""Release variants for the Blood planner, isolated from the pinned runtime."""
from pathlib import Path
import shutil, sys

src = Path(__file__).resolve().parent.parent
base = (src / 'direct.blood').read_text()
output = Path(sys.argv[1])
def save(name, body):
    if len(sys.argv) > 2 and name not in sys.argv[2:]:
        return
    dst = output/name
    shutil.copytree(src, dst, ignore=shutil.ignore_patterns(".blood", "libpvs_core.so", "pvs_core.h"))
    (dst/'direct.blood').write_text(body)

def sized(s,n):
    return s.replace('indices: Vec.with_capacity<u32>(256),',f'''indices: Vec.with_capacity<u32>(if from_tick == 0u32 {{ 256u64 }} else {{ {n}u64 }}),''')
def packets(s):
    s=s.replace('    chunk_inputs: Vec<(u32, f32)>\n', '    chunk_start: u64\n    chunk_end: u64\n')
    s=s.replace('    chunk_inputs: Vec<(u32, f32)>,', '    chunk_inputs: [u8],')
    s=s.replace('    while chi < chunk_inputs.len() {', '    while chi < chunk_inputs.len() / 8u64 {')
    s=s.replace('let chunk_id = chunk_inputs[chi].0', 'let chunk_id = std.bytes.load_u32_le(chunk_inputs, chi * 8u64)')
    s=s.replace('let distance = chunk_inputs[chi].1', 'let distance = std.f32.from_bits(std.bytes.load_u32_le(chunk_inputs, chi * 8u64 + 4u64))')
    a=s.index('        let chunk_inputs = Vec.')
    b=s.index('        inputs.push(',a)
    s=s[:a]+'''        let chunk_start = r.pos()
        r.skip(chunk_input_count * 8u64)?
        let chunk_end = r.pos()

'''+s[b:]
    return s.replace('            chunk_inputs,','            chunk_start,\n            chunk_end,').replace('            inputs[s].chunk_inputs,','            pack[inputs[s].chunk_start..inputs[s].chunk_end],')
def lists(s):
    a=s.index('    let force_list = Vec.')
    b=s.index('    let session_count',a)
    s=s[:a]+'''    let force_start = r.pos()
    r.skip(force_count * 4u64)?
    let force_list = pack[force_start..r.pos()]
    let global_count = r.u32_le()?.to_u64()
    let global_start = r.pos()
    r.skip(global_count * 4u64)?
    let global_overrides = pack[global_start..r.pos()]

'''+s[b:]
    return s.replace('force_list: Vec<u32>', 'force_list: [u8]').replace('global_overrides: Vec<u32>', 'global_overrides: [u8]').replace('force_list[fl]', 'std.bytes.load_u32_le(force_list, fl)').replace('global_overrides[gi]', 'std.bytes.load_u32_le(global_overrides, gi)').replace('        fl += 1\n','        fl += 4u64\n').replace('        gi += 1\n    }\n\n    let si', '        gi += 4u64\n    }\n\n    let si')
def rough(s):
    return s.replace('indices: Vec.with_capacity<u32>(256),','''indices: Vec.with_capacity<u32>(if from_tick == 0u32 || chunk_inputs.len() < 4u64 { 256u64 } else { 4096u64 }),''').replace('states: Vec.new<PlanEntry>(),','states: Vec.with_capacity<PlanEntry>(64),')
def streamed(s):
    reader=(src/'tests'/'reader-template.txt').read_text()
    a=s.index('struct DirectSessionInput')
    b=s.index('fn direct_add_entity_with_meta(')
    c=s.index('fn direct_apply_chain(')
    front=s[:a]+s[b:c]
    start=s.index('    let threshold =')
    stop=s.index('    DirectPlan { indices: run.indices')
    decoder=reader[:reader.index('    let threshold =')]+s[start:stop]+reader[reader.index('    .Some(DirectPlan { indices:'):]
    return front+decoder+s[s.index('// The ABI accepts'):]
def sized_sparse(s):
    return s.replace('indices: Vec.with_capacity<u32>(256),','''indices: Vec.with_capacity<u32>(
            if from_tick == 0u32 || contents_len < 1024u32 { 256u64 }
            else if contents_len >= 8192u32 { 8192u64 }
            else { contents_len.to_u64() },
        ),''').replace('states: Vec.new<PlanEntry>(),','states: Vec.with_capacity<PlanEntry>(64),')
borrow=lists(packets(base))
stream=streamed(borrow)
def budget(s):
    return s.replace('indices: Vec.with_capacity<u32>(256),','''indices: Vec.with_capacity<u32>(
            if from_tick == 0u32 || chunk_inputs.len() < 16u64 { 256u64 }
            else if chunk_inputs.len() >= 512u64 { 8192u64 }
            else { chunk_inputs.len() * 16u64 },
        ),''').replace('states: Vec.new<PlanEntry>(),','states: Vec.with_capacity<PlanEntry>(64),')
def limited(s):
    return sized_sparse(s).replace('if from_tick == 0u32 || contents_len < 1024u32','if from_tick == 0u32 || chunk_inputs.len() < 64u64 || contents_len < 1024u32')
save('listcap',sized_sparse(borrow))
save('budget',budget(borrow))
save('limited',limited(borrow))
