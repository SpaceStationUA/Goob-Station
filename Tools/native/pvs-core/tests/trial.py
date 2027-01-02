from pathlib import Path
import os,shutil
src=Path(__file__).resolve().parents[1]
root=Path(os.environ['RUNNER_TEMP'])
base=(src/'direct.blood').read_text()
start=base.index('        for ci in 0..count {')
end=base.index('        chi += 1\n    }',start)
body=base[start:end]
def write(name,data):
    out=root/name
    shutil.copytree(src,out)
    (out/'direct.blood').write_text(data)
def replace_body(new):
    return base[:start]+new+base[end:]
cache=body.replace('                if (run.seen_bits[w] & bit) != 0u64 {','                let seen = run.seen_bits[w]\n                if (seen & bit) != 0u64 {').replace('run.seen_bits[w] = run.seen_bits[w] | bit','run.seen_bits[w] = seen | bit')
write('seen',replace_body(cache))
# Load next state independently, but admit each index in the original order.
helper='''@inline
fn direct_lane(
    mut run: DirectRun, idx: u32, meta: RawMeta, d: RawPvsData, vis_mask: u32, previous: u32,
) needs { std.Unsafe } {
    let i = idx.to_u64()
    let w = i >> 6u64
    let bit = 1u64 << (i & 63u64)
    let seen = run.seen_bits[w]
    let vm = meta.vis_mask.to_u32()
    if (seen & bit) == 0u64 && (vis_mask & vm) == vm {
        if d.last_seen == previous && (meta.flags & 0x7fu8) < 4 {
            run.seen_bits[w] = seen | bit
            run.indices.push(idx)
            if d.entity_last_acked < run.from_tick || d.last_left_view >= run.from_tick {
                run.states.push(PlanEntry { index: idx, action: 2u32, base_tick: d.entity_last_acked })
            } else if meta.last_modified > run.from_tick {
                run.states.push(PlanEntry { index: idx, action: 3u32, base_tick: run.from_tick })
            }
        } else if run.budget.new_count < run.budget.new_limit && run.budget.enter_count < run.budget.enter_limit {
            let _ = direct_add_entity_with_meta(mut run, idx, i, w, bit, meta)
        }
    }
}

'''
for n in (2,4):
    ids=range(n)
    loop=f'''        let lane_pos = 0u64
        if may_continue {{
            while lane_pos + {n}u64 <= count {{
'''
    for k in ids:
        loop+=f'                let x{k} = contents_ptr.read_at(start + lane_pos + {k}u64)\n'
    guard=' || '.join(f'x{k}.to_u64() >= run.meta_len' for k in ids)
    loop+=f'                if {guard} {{\n                    break\n                }}\n'
    for k in ids:
        loop+=f'                let m{k} = meta_ptr.read_at(x{k}.to_u64())\n                let d{k} = data_ptr.read_at(x{k}.to_u64())\n'
    for k in ids:
        loop+=f'                direct_lane(mut run, x{k}, m{k}, d{k}, vis_mask, previous)\n'
    loop+=f'                lane_pos += {n}u64\n            }}\n        }}\n'
    loop+=cache.replace('for ci in 0..count','for ci in lane_pos..count')
    code=replace_body(loop).replace('fn direct_run_session(',helper+'fn direct_run_session(')
    write('batch'+str(n),code)
