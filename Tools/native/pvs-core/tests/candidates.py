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
def flat(s):
    i=s.index('            if i < run.meta_len {',s.index('        for ci in 0..count {'))
    j=s.index('        chi += 1\n    }',i)
    return s[:i]+'''            if i >= run.meta_len {
                continue
            }
            let w = i >> 6u64
            let bit = 1u64 << (i & 63u64)
            let word = run.seen_bits[w]
            if (word & bit) != 0u64 {
                continue
            }
            let meta = meta_ptr.read_at(i)
            let vm = meta.vis_mask.to_u32()
            if (vis_mask & vm) != vm {
                continue
            }
            let d = data_ptr.read_at(i)
            if !may_continue || d.last_seen != previous || (meta.flags & 0x7fu8) >= 4 {
                if !may_continue || (run.budget.new_count < new_limit && run.budget.enter_count < enter_limit) {
                    let _ = direct_add_entity_with_meta(mut run, idx, i, w, bit, meta)
                }
                continue
            }
            run.seen_bits[w] = word | bit
            run.indices.push(idx)
            if d.entity_last_acked < from_tick || d.last_left_view >= from_tick {
                run.states.push(PlanEntry { index: idx, action: 2u32, base_tick: d.entity_last_acked })
            } else if meta.last_modified > from_tick {
                run.states.push(PlanEntry { index: idx, action: 3u32, base_tick: from_tick })
            }
        }
'''+s[j:]
def pairs(s):
    i=s.index('        for ci in 0..count {')
    j=s.index('        chi += 1\n    }',i)
    body=s[s.index('                let w = i >> 6u64',i):j]
    body=body[:body.rindex('            }\n        }')]
    # Avoid "continue" in a fused first branch.
    body=body.replace('                if (run.seen_bits[w] & bit) != 0u64 {\n                    continue\n                }\n                let meta = meta_ptr.read_at(i)\n','                if (run.seen_bits[w] & bit) == 0u64 {\n').replace('                    let d = data_ptr.read_at(i)\n','')+'                }\n'
    body=body.replace('                let w =','                let meta = meta_ptr.read_at(i)\n                let d = data_ptr.read_at(i)\n                let w =')
    return s[:i]+'''        let ci = 0u64
        while ci + 1u64 < count {
            let one = contents_ptr.read_at(start + ci)
            let two = contents_ptr.read_at(start + ci + 1u64)
            ci += 2u64
            if one.to_u64() < run.meta_len {
                let idx = one
                let i = idx.to_u64()
'''+body+'''            }
            if two.to_u64() < run.meta_len {
                let idx = two
                let i = idx.to_u64()
'''+body+'''            }
        }
        if ci < count {
            let idx = contents_ptr.read_at(start + ci)
            let i = idx.to_u64()
            if i < run.meta_len {
'''+body+'''            }
        }
'''+s[j:]
def split(s):
    i=s.index('    let threshold =')
    j=s.index('    .Some(DirectPlan { indices:',i) if '    .Some(DirectPlan { indices:' in s else s.index('    DirectPlan { indices:',i)
    return s[:s.index('fn direct_run_session(')]+'''fn direct_run_chunks(
    mut run: DirectRun,
    chunks_addr: u64,
    chunk_count: u32,
    contents_addr: u64,
    contents_len: u32,
    view_size: f32,
    chunk_size: f32,
    vis_mask: u32,
    new_limit: u32,
    enter_limit: u32,
    chunk_inputs: [u8],
) needs { std.Unsafe } {
    let meta_ptr = std.ffi.Ptr.from_raw<RawMeta>(run.meta_addr)
    let data_addr = run.data_addr
    let cur_tick = run.cur_tick
    let from_tick = run.from_tick
    let requested_full = run.requested_full
'''+s[i:j]+'''}

'''+s[s.index('fn direct_run_session('):i]+'''    direct_run_chunks(mut run, chunks_addr, chunk_count, contents_addr, contents_len, view_size,
        chunk_size, vis_mask, new_limit, enter_limit, chunk_inputs)
'''+s[j:]
def early(s):
    i=s.index('            let w = i >> 6u64',s.index('        for ci in 0..count {'))
    j=s.index('        chi += 1\n    }',i)
    x=s[i:j].replace('            let meta = meta_ptr.read_at(i)\n','').replace('            let d = data_ptr.read_at(i)\n','')
    return s[:i]+'''            let meta = meta_ptr.read_at(i)
            let d = data_ptr.read_at(i)
'''+x+s[j:]
t=budget(borrow)
save('listcap',sized_sparse(borrow))
save('budget',t)
save('early',early(flat(t)))
save('flat',flat(t))
save('pairs',pairs(t))
save('split',split(t))
save('reader',split(sized_sparse(stream)))
