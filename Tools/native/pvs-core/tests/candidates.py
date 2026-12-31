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

def replace(code, target, new):
    assert target in code, target
    return code.replace(target, new, 1)

def hot(code):
    target = '    let entered_since_last_sent = run.from_tick == 0'
    return replace(code,target,'''    // Pirate: the stable case needs only the visibility index.
    if !run.requested_full && d.last_seen != 0 && d.last_seen == run.cur_tick - 1
        && d.entity_last_acked >= run.from_tick && d.last_left_view < run.from_tick
        && meta.last_modified <= run.from_tick {
        run.seen_bits[w] = run.seen_bits[w] | bit
        run.indices.push(idx)
        return true
    }

''' + target)

def split(code):
    start = code.index('    let entering = entered_since_last_sent')
    end = code.index('    if entered_since_last_sent',start)
    code = code[:start]+code[end:]
    start = code.index('    let action = if run.requested_full')
    end = code.index('    true\n}', start)
    return code[:start]+'''    // Pirate: when from_tick is zero all admitted slots are entering.
    run.seen_bits[w] = run.seen_bits[w] | bit
    run.indices.push(idx)
    if run.requested_full {
        run.states.push(PlanEntry { index: idx, action: 1u32, base_tick: 0u32 })
    } else if entered_since_last_sent || d.entity_last_acked < run.from_tick || d.last_left_view >= run.from_tick {
        run.states.push(PlanEntry { index: idx, action: 2u32, base_tick: d.entity_last_acked })
    } else if meta.last_modified > run.from_tick {
        run.states.push(PlanEntry { index: idx, action: 3u32, base_tick: run.from_tick })
    }
''' + code[end:]

def early(code):
    target = '    while chi < chunk_inputs.len() {'
    return replace(code,target,target+'''
        // Pirate: from tick zero every new slot must pass both limits.
        // Previously admitted slots cannot append a second entry.
        if from_tick == 0u32 && (run.budget.new_count >= new_limit || run.budget.enter_count >= enter_limit) {
            break
        }
''')

def loaded(code, n, inline=False):
    # Stage loads of independent candidates together, then apply the original budget in order.
    start = code.index('fn direct_add_entity_with_meta(')
    body = code.index('    if d.last_seen == run.cur_tick', start)
    end = code.index('fn direct_add_entity(mut run:', body)
    sig = code[start:body].split('    let data_ptr = ')[0]
    dcode = sig.replace('fn direct_add_entity_with_meta(', 'fn direct_add_loaded(').replace('    i: u64,\n','').replace('    meta: RawMeta,','    meta: RawMeta,\n    d: RawPvsData,')
    code = code[:body]+'''    direct_add_loaded(mut run, idx, w, bit, meta, d)
}

''' + ('@inline\n' if inline else '')+dcode+code[body:end]+'''@inline
fn direct_visible(
    mut run: DirectRun,
    idx: u32,
    mask: u32,
    meta: RawMeta,
    d: RawPvsData,
) needs { std.Unsafe } {
    let w = idx.to_u64() >> 6u64
    let bit = 1u64 << (idx.to_u64() & 63u64)
    let vm = meta.vis_mask.to_u32()
    if (run.seen_bits[w] & bit) == 0u64 && (mask & vm) == vm {
        let _ = direct_add_loaded(mut run, idx, w, bit, meta, d)
    }
}

''' + code[end:]
    target = '    let contents_ptr = std.ffi.Ptr.from_raw<u32>(contents_addr)'
    code = replace(code,target,target+'\n    let data_ptr = std.ffi.Ptr.from_raw<RawPvsData>(data_addr)')
    text='        let offset = 0u64\n        while offset + %du64 <= count {\n'%n
    for i in range(n):
        text+=f"            let id{i} = contents_ptr.read_at(start + offset + {i}u64)\n"
    text+="            if "+" || ".join(f"id{i}.to_u64() >= run.meta_len" for i in range(n))+" {\n                break\n            }\n"
    for i in range(n):
        text+=f"            let m{i} = meta_ptr.read_at(id{i}.to_u64())\n            let d{i} = data_ptr.read_at(id{i}.to_u64())\n"
    for i in range(n):
        text+=f"            direct_visible(mut run, id{i}, vis_mask, m{i}, d{i})\n"
    text+=f"            offset += {n}u64\n        }}\n        for ci in offset..count {{"
    return replace(code, '        for ci in 0..count {', text)

def fast_chunk(code):
    target = '    let contents_ptr = std.ffi.Ptr.from_raw<u32>(contents_addr)'
    code = replace(code,target,target+'\n    let data_ptr = std.ffi.Ptr.from_raw<RawPvsData>(data_addr)')
    target = '                    let _ = direct_add_entity_with_meta(mut run, idx, i, w, bit, meta)\n                }\n            }\n        }\n        chi'
    return replace(code,target,'''                    let d = data_ptr.read_at(i)
                    if (meta.flags & 0x7fu8) < 4 && !requested_full && d.last_seen != 0 && d.last_seen == cur_tick - 1
                        && d.entity_last_acked >= from_tick && d.last_left_view < from_tick && meta.last_modified <= from_tick {
                        run.seen_bits[w] = run.seen_bits[w] | bit
                        run.indices.push(idx)
                    } else {
                        let _ = direct_add_entity_with_meta(mut run, idx, i, w, bit, meta)
                    }
                }
            }
        }
        chi''')

save('budget', early(base))
save('hot', hot(base))
save('split', split(base))
save('chunk', fast_chunk(base))
save('load', loaded(base,1))
save('pair', loaded(base,2))
save('four', loaded(base,4))
save('duo', loaded(base,2,True))

def always_inline(code):
    return replace(code, 'fn direct_add_entity_with_meta(', '@inline\nfn direct_add_entity_with_meta(')

def guard(code):
    return replace(fast_chunk(code), '!requested_full && d.last_seen != 0 && d.last_seen == cur_tick - 1', 'from_tick != 0 && cur_tick != 0 && !requested_full && d.last_seen != 0 && d.last_seen == cur_tick - 1')

def steady(code):
    code = replace(guard(code), ' && meta.last_modified <= from_tick {', ' {')
    return replace(code, '                        run.indices.push(idx)\n', '''                        run.indices.push(idx)
                        if meta.last_modified > from_tick {
                            run.states.push(PlanEntry { index: idx, action: 3u32, base_tick: from_tick })
                        }
''')

save('combine', early(split(base)))
save('guard', guard(early(split(base))))
save('inlined', always_inline(early(split(base))))
save('steady', steady(early(split(base))))

def read_history(code):
    # Read history once, including in the fallback path.
    start = code.index('fn direct_add_entity_with_meta(')
    body = code.index('    if d.last_seen == run.cur_tick', start)
    sig = code[start:body].split('    let data_ptr = ')[0]
    dcode = sig.replace('fn direct_add_entity_with_meta(', 'fn direct_add_loaded(').replace('    i: u64,\n','').replace('    meta: RawMeta,','    meta: RawMeta,\n    d: RawPvsData,')
    code = code[:body]+'''    direct_add_loaded(mut run, idx, w, bit, meta, d)
}

''' +dcode+code[body:]
    return replace(code,'                        let _ = direct_add_entity_with_meta(mut run, idx, i, w, bit, meta)', '                        let _ = direct_add_loaded(mut run, idx, w, bit, meta, d)')

def hoist(code):
    target = '    let chi = 0u64'
    code = replace(code, target, '''    let may_continue = !requested_full && from_tick != 0 && cur_tick > 1
    let previous = if may_continue { cur_tick - 1 } else { 0u32 }
''' + target)
    return replace(code,'(meta.flags & 0x7fu8) < 4 && from_tick != 0 && cur_tick != 0 && !requested_full && d.last_seen != 0 && d.last_seen == cur_tick - 1',
                   'may_continue && d.last_seen == previous && (meta.flags & 0x7fu8) < 4')

def previous(code):
    code = replace(code, '    cur_tick: u32\n    from_tick: u32', '    cur_tick: u32\n    previous: u32\n    from_tick: u32')
    code = replace(code, '    let run = DirectRun {', '''    // Use the tick already rejected by the first guard if no previous tick qualifies.
    let prior = if cur_tick == 0 { 0xFFFF_FFFFu32 } else { cur_tick - 1 }
    let previous = if from_tick == 0 || prior == 0 { cur_tick } else { prior }
    let run = DirectRun {''')
    code = replace(code, '        cur_tick,\n        from_tick,', '        cur_tick,\n        previous,\n        from_tick,')
    return replace(code, '''    let entered_since_last_sent = run.from_tick == 0
        || d.last_seen == 0
        || d.last_seen != run.cur_tick - 1''', '    let entered_since_last_sent = d.last_seen != run.previous')

def cached(code):
    code = replace(code, '    let chi = 0u64', '''    let last_map = 0x1_0000_0000u64
    let last_root = 0x1_0000_0000u64
    let chi = 0u64''')
    code = replace(code, '''        if !direct_add_entity(mut run, map_idx) {
            chi += 1
            continue
        }
        if same_root_map == 0u8 {
            if !direct_add_entity(mut run, root_idx) {
                chi += 1
                continue
            }
        }''','''        if map_idx.to_u64() != last_map {
            if !direct_add_entity(mut run, map_idx) {
                chi += 1
                continue
            }
            last_map = map_idx.to_u64()
        }
        if same_root_map == 0u8 && root_idx.to_u64() != last_root {
            if !direct_add_entity(mut run, root_idx) {
                chi += 1
                continue
            }
            last_root = root_idx.to_u64()
        }''')
    return code

def reused_seen(code):
    start = code.index('        for ci in 0..count {')
    pre,body = code[:start],code[start:]
    body = replace(body, '                if (run.seen_bits[w] & bit) != 0u64 {','                let seen = run.seen_bits[w]\n                if (seen & bit) != 0u64 {')
    return pre+replace(body, '                        run.seen_bits[w] = run.seen_bits[w] | bit','                        run.seen_bits[w] = seen | bit')

def adapt(code):
    target = '    let entered_since_last_sent = run.from_tick == 0'
    code = replace(code, target, '''    if run.from_tick != 0 && d.last_seen != 0 && d.last_seen == run.cur_tick - 1 {
        run.seen_bits[w] = run.seen_bits[w] | bit
        run.indices.push(idx)
        if run.requested_full {
            run.states.push(PlanEntry { index: idx, action: 1u32, base_tick: 0u32 })
        } else if d.entity_last_acked < run.from_tick || d.last_left_view >= run.from_tick {
            run.states.push(PlanEntry { index: idx, action: 2u32, base_tick: d.entity_last_acked })
        } else if meta.last_modified > run.from_tick {
            run.states.push(PlanEntry { index: idx, action: 3u32, base_tick: run.from_tick })
        }
        return true
    }
    direct_enter(mut run, idx, w, bit, d.entity_last_acked)
}

fn direct_enter(mut run: DirectRun, idx: u32, w: u64, bit: u64, acked: u32) -> bool {
    if run.budget.new_count >= run.budget.new_limit || run.budget.enter_count >= run.budget.enter_limit {
        return false
    }
    run.budget.enter_count += 1
    if acked == 0 {
        run.budget.new_count += 1
    }
    run.seen_bits[w] = run.seen_bits[w] | bit
    run.indices.push(idx)
    if run.requested_full {
        run.states.push(PlanEntry { index: idx, action: 1u32, base_tick: 0u32 })
    } else {
        run.states.push(PlanEntry { index: idx, action: 2u32, base_tick: acked })
    }
    true
}

'''+target)
    return code[:code.index(target)]+code[code.index('fn direct_add_entity(mut run:'):]

fast = hoist(steady(early(split(base))))
save('fast', fast)
save('plain', hoist(steady(early(base))))
save('reuse', read_history(fast))
save('fresh', hoist(guard(early(base))))
save('checked', previous(early(split(base))))
save('gates', previous(always_inline(early(split(base)))))
save('adapted', always_inline(adapt(early(base))))
save('merged', cached(read_history(fast)))
save('seen', reused_seen(read_history(fast)))

def hybrid(code):
    code = previous(code)
    return replace(code, '''    let may_continue = !requested_full && from_tick != 0 && cur_tick > 1
    let previous = if may_continue { cur_tick - 1 } else { 0u32 }''',
        '    let may_continue = !requested_full && previous != cur_tick')

def limit_admission(code):
    return replace(code, '''                    } else {
                        let _ = direct_add_entity_with_meta(mut run, idx, i, w, bit, meta)''', '''                    } else if d.last_seen == previous || (run.budget.new_count < new_limit && run.budget.enter_count < enter_limit) {
                        let _ = direct_add_entity_with_meta(mut run, idx, i, w, bit, meta)''')

save('hybrid', hybrid(fast))
save('clipped', limit_admission(hybrid(fast)))
save('fullguard', limit_admission(hybrid(hoist(steady(early(base))))))

def carry(code):
    code = replace(code, '''(meta.flags & 0x7fu8) < 4
                        && d.entity_last_acked >= from_tick && d.last_left_view < from_tick {''','''(meta.flags & 0x7fu8) < 4 {''')
    return replace(code, '''                        if meta.last_modified > from_tick {''', '''                        if d.entity_last_acked < from_tick || d.last_left_view >= from_tick {
                            run.states.push(PlanEntry { index: idx, action: 2u32, base_tick: d.entity_last_acked })
                        } else if meta.last_modified > from_tick {''')

def cap(code, keep=False):
    term = ' || d.last_seen == previous' if keep else ''
    return replace(code, '''                    } else {
                        let _ = direct_add_entity_with_meta(mut run, idx, i, w, bit, meta)''', '''                    } else if !may_continue'''+term+''' || (run.budget.new_count < new_limit && run.budget.enter_count < enter_limit) {
                        let _ = direct_add_entity_with_meta(mut run, idx, i, w, bit, meta)''')

plain = hoist(steady(early(base)))
save('carry', carry(plain))
save('capped', cap(carry(plain)))
save('limits', cap(plain, True))
save('regather', read_history(cap(carry(plain))))
