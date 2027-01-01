# SPDX-License-Identifier: AGPL-3.0-or-later
import os, shutil
from pathlib import Path
src=Path(__file__).resolve().parents[1]
base=(src/'direct.blood').read_text()
def emit(label, data):
    target=Path(os.environ['RUNNER_TEMP'])/label
    shutil.copytree(src,target)
    (target/'direct.blood').write_text(data)
    assert data != base

def sub(s, old, new):
    assert s.count(old)==1,old
    return s.replace(old,new)
slow='''                        let _ = direct_add_entity_with_meta(mut run, idx, i, w, bit, meta)'''
stop=slow+'''
                        // Pirate: at tick zero a further unseen slot would exceed the same limit.
                        if from_tick == 0u32 && (run.budget.new_count >= new_limit || run.budget.enter_count >= enter_limit) {
                            break
                        }'''
emit('stop',sub(base,slow,stop))
p=base.index('                    // Pirate: a previous-tick')
q=base.index('\n                }\n            }\n        }\n        chi',p)
emit('admission',base[:p]+'''                    let d = data_ptr.read_at(i)
                    if !may_continue {
'''+stop+'''
                        continue
                    }
                    if (meta.flags & 0x7fu8) >= 4 || d.last_seen == cur_tick {
                        continue
                    }
                    // Pirate: only entities absent last tick consume the admission budget.
                    let returning = d.last_seen != previous
                    if returning {
                        if run.budget.new_count >= new_limit || run.budget.enter_count >= enter_limit {
                            continue
                        }
                        run.budget.enter_count += 1
                        if d.entity_last_acked == 0u32 {
                            run.budget.new_count += 1
                        }
                    }
                    run.seen_bits[w] = run.seen_bits[w] | bit
                    run.indices.push(idx)
                    if returning || d.entity_last_acked < from_tick || d.last_left_view >= from_tick {
                        run.states.push(PlanEntry { index: idx, action: 2u32, base_tick: d.entity_last_acked })
                    } else if meta.last_modified > from_tick {
                        run.states.push(PlanEntry { index: idx, action: 3u32, base_tick: from_tick })
                    }'''+base[q:])
# History and metadata come from independent base addresses. Read them together for unique slots.
a='''                let meta = meta_ptr.read_at(i)
                let vm = meta.vis_mask.to_u32()
                if (vis_mask & vm) == vm {'''
prior=sub(base,'                    let d = data_ptr.read_at(i)\n','')
prior=sub(prior,a,'                let d = data_ptr.read_at(i)\n'+a)
emit('prior',prior)
# Saturated chunks still admit previous-tick entities. Avoid pulling metadata for all others.
short=sub(base,'        for ci in 0..count {','''        let saturated = may_continue && (run.budget.new_count >= new_limit || run.budget.enter_count >= enter_limit)
        for ci in 0..count {''')
short=sub(short,a,'''                if saturated && data_ptr.read_at(i).last_seen != previous {
                    continue
                }
'''+a)
emit('short',short)
