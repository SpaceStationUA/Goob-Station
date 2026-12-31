# SPDX-License-Identifier: AGPL-3.0-or-later
from pathlib import Path
import shutil,sys
p=Path(__file__).resolve().parent.parent
s=(p/'solver.blood').read_text()
def heap(s):
    a=s.index('    let root = root_in',s.index('fn sift_down_delta('))
    b=s.index('\n}',a)
    return s[:a]+'''    let root = root_in
    let idx_ro = std.ffi.Ptr.as_const<u32>(sort_idx)
    let item = idx_ro.read_at(root)
    let value = mole_delta.read_at(item.to_u64())
    while root * 2u64 + 1u64 < end {
        let child = root * 2u64 + 1u64
        let swap = root
        let swap_val = value
        let c_val = mole_delta.read_at(idx_ro.read_at(child).to_u64())
        if c_val > swap_val {
            swap = child
            swap_val = c_val
        }
        if child + 1u64 < end {
            let r_val = mole_delta.read_at(idx_ro.read_at(child + 1u64).to_u64())
            if r_val > swap_val {
                swap = child + 1u64
            }
        }
        if swap == root {
            break
        }
        sort_idx.write_at(root, idx_ro.read_at(swap))
        root = swap
    }
    if root != root_in {
        sort_idx.write_at(root, item)
    }'''+s[b:]
def back(s):
    return s.replace('let nb_u32 = eq_neighbor(adj_bits, adj_slots, t, dir_idx)','let nb_u32 = adj_slots.read_at(t * 4u64 + dir_idx)').replace('if adj_bits.read_at(nb) == 0u8 || sc_ro.read_at(nb) == slow_gen {','if sc_ro.read_at(nb) == slow_gen {')
def local(s):
    for role in ('giver','taker'):
        a=s.index('            let qi = 0u64',s.index('            let '+role+' = ',s.index('    // Slow-pass BFS')))
        b=s.index('            let back = qlen',a)
        t=s[a:b].replace(f'md_ro.read_at({role})','remaining')
        t=t.replace(f'mole_delta.write_at({role}, 0.0f32)', 'remaining = 0.0f32').replace(f'mole_delta.write_at({role}, {role[0]}d + nd)', f'remaining = {role[0]}d + nd')
        s=s[:a]+f'            let remaining = md_ro.read_at({role})\n'+t+f'            mole_delta.write_at({role}, remaining)\n'+s[b:]
    return s
def cached(s,lazy):
    i=s.index('fn transfer_moles_inplace(')
    s=s[:i]+'''fn eq_connections(
    adj_bits: std.ffi.Ptr<u8>,
    adj_slots: std.ffi.Ptr<u32>,
    slot: u64,
) -> u8 needs { std.Unsafe } {
    let mask = 0u8
    for k in 0..4u64 {
        if eq_neighbor(adj_bits, adj_slots, slot, k) != INVALID_SLOT {
            mask = mask | (1u8 << k.to_u8())
        }
    }
    mask
}

'''+s[i:]
    if not lazy:
        s=s.replace('    // Slow-pass BFS', '''    for i in 0..tc {
        fast_done.write_at(i, eq_connections(adj_bits, adj_slots, i))
    }

    // Slow-pass BFS''')
    a=s.index('    // Slow-pass BFS')
    b=s.index('    // Finalize all transfers',a)
    t=s[a:b]
    fetch='''                let mask = fd_ro.read_at(cur)
'''
    if lazy:
        fetch+='''                if (mask & 128u8) == 0u8 {
                    mask = eq_connections(adj_bits, adj_slots, cur) | 128u8
                    fast_done.write_at(cur, mask)
                }
'''
    t=t.replace('                for k in 0..4u64 {',fetch+'                for k in 0..4u64 {')
    t=t.replace('''                    let nb_u32 = eq_neighbor(adj_bits, adj_slots, cur, k)
                    if nb_u32 == INVALID_SLOT {
                        continue
                    }''','''                    if (mask & (1u8 << k.to_u8())) == 0u8 {
                        continue
                    }
                    let nb_u32 = adj_slots.read_at(cur * 4u64 + k)''')
    return (s[:a]+t+s[b:]).replace('        if (tf_ro.read_at(i) & TILE_MODIFIED) != 0u8 {','''        fast_done.write_at(i, if did_sort { 1u8 } else { 0u8 })
        if (tf_ro.read_at(i) & TILE_MODIFIED) != 0u8 {''')
b=back(s)
for name,candidate in [('heap',heap(s)),('back',b),('local',local(b)),('eager',cached(b,False)),('lazy',cached(b,True)),('mix',heap(cached(local(b),True)))]:
    folder=Path(sys.argv[1])/name
    folder.mkdir()
    for f in p.glob('*.blood'):shutil.copy(f,folder/f.name)
    (folder/'solver.blood').write_text(candidate)
