# SPDX-License-Identifier: AGPL-3.0-or-later
import os, shutil,textwrap
from pathlib import Path
src=Path(__file__).resolve().parents[1]
base=(src/'direct.blood').read_text()
def emit(label, data):
    target=Path(os.environ['RUNNER_TEMP'])/label
    shutil.copytree(src,target)
    (target/'direct.blood').write_text(data)
    assert data != base

a=base.index('        for ci in 0..count {')
b=base.index('        chi += 1\n    }',a)
body=base[a:b]
regular=body.replace('may_continue && d.last_seen == previous', 'd.last_seen == previous').replace('!may_continue || (run.budget.new_count < new_limit && run.budget.enter_count < enter_limit)','run.budget.new_count < new_limit && run.budget.enter_count < enter_limit')
start=body.index('                    // Pirate: a previous-tick entity')
end=body.index('\n                }\n            }\n        }',start)
initial=body[:start]+'''                    let _ = direct_add_entity_with_meta(mut run, idx, i, w, bit, meta)
                    if from_tick == 0u32 && (run.budget.new_count >= new_limit || run.budget.enter_count >= enter_limit) {
                        break
                    }'''+body[end:]
saturated='''        // Pirate: no new entries fit. Only entities visible on the previous tick can still be sent.
        for ci in 0..count {
            let idx = contents_ptr.read_at(start + ci)
            let i = idx.to_u64()
            if i >= run.meta_len {
                continue
            }
            let d = data_ptr.read_at(i)
            if d.last_seen != previous {
                continue
            }
            let w = i >> 6u64
            let bit = 1u64 << (i & 63u64)
            if (run.seen_bits[w] & bit) != 0u64 {
                continue
            }
            let meta = meta_ptr.read_at(i)
            let vm = meta.vis_mask.to_u32()
            if (vis_mask & vm) != vm || (meta.flags & 0x7fu8) >= 4 {
                continue
            }
            run.seen_bits[w] = run.seen_bits[w] | bit
            run.indices.push(idx)
            if d.entity_last_acked < from_tick || d.last_left_view >= from_tick {
                run.states.push(PlanEntry { index: idx, action: 2u32, base_tick: d.entity_last_acked })
            } else if meta.last_modified > from_tick {
                run.states.push(PlanEntry { index: idx, action: 3u32, base_tick: from_tick })
            }
        }
'''
def fork(cond, code):
    return '        if '+cond+' {\n'+textwrap.indent(code,'    ')+'            chi += 1\n            continue\n        }\n\n'
limit='run.budget.new_count >= new_limit || run.budget.enter_count >= enter_limit'
branch=fork('may_continue && ('+limit+')',saturated)
special=fork('!may_continue',initial)
emit('segmented',base[:a]+branch+body+base[b:])
emit('initial',base[:a]+special+regular+base[b:])
emit('split',base[:a]+special+fork(limit,saturated)+regular+base[b:])
# Test a minimal specialisation for the hot path, sharing cold admission code with the overrides.
prefix='''// Pirate: a full-state or initial session does not use previous-tick shortcuts.
fn direct_scan_initial(
    mut run: DirectRun, contents_addr: u64, start: u64, count: u64, vis_mask: u32
) needs { std.Unsafe } {
    let contents_ptr = std.ffi.Ptr.from_raw<u32>(contents_addr)
    let meta_ptr = std.ffi.Ptr.from_raw<RawMeta>(run.meta_addr)
'''
cold=prefix+textwrap.indent(textwrap.dedent(initial),'    ').replace('from_tick ==','run.from_tick ==').replace('>= new_limit','>= run.budget.new_limit').replace('>= enter_limit','>= run.budget.enter_limit')+'}\n\n'
helper=base[:a].replace('fn direct_run_session(',cold+'fn direct_run_session(')
call='        direct_scan_initial(mut run, contents_addr, start, count, vis_mask)\n'
emit('helper',helper+fork('!may_continue',call)+regular+base[b:])
# Only call the override helper when processing an exceptional slot in an exhausted chunk.
trial=body[:start]+'''                    let d = data_ptr.read_at(i)
                    if d.last_seen == previous && (meta.flags & 0x7fu8) < 4 {
                        run.seen_bits[w] = run.seen_bits[w] | bit
                        run.indices.push(idx)
                        if d.entity_last_acked < from_tick || d.last_left_view >= from_tick {
                            run.states.push(PlanEntry { index: idx, action: 2u32, base_tick: d.entity_last_acked })
                        } else if meta.last_modified > from_tick {
                            run.states.push(PlanEntry { index: idx, action: 3u32, base_tick: from_tick })
                        }
                    } else {
                        let _ = direct_add_entity_with_meta(mut run, idx, i, w, bit, meta)
                    }'''+body[end:]
emit('general',helper+fork('!may_continue',call)+fork(limit,saturated)+trial+base[b:])
