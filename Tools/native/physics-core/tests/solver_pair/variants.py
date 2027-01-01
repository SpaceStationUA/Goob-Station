from pathlib import Path
import sys, shutil
src=Path(__file__).resolve().parents[2]
base=(src/'solver.blood').read_text()

def scratch(s):
    start=s.index('fn solve_position_constraints(')
    end=s.index('fn solve_island(',start)
    block=s[start:end]
    left=block.index('    let c_index_a')
    right=block.index('    let c_radius_a',left)
    block=block[:left]+'''    // Pirate: initialization already put each contact's masses and indices in scratch.
    // Positions still need the original point count, even for a reduced velocity constraint.
    let scratch = std.ffi.Ptr.from_raw<RawContactScratch>(a.scratch_contacts_ptr)
'''+block[right:]
    block=block.replace('        let idx_a =','        let sc = scratch.read_at(ci)\n        let idx_a =')
    for field in ['index_a','index_b','inv_mass_a','inv_mass_b','inv_i_a','inv_i_b']:
        old=f'c_{field}.read_at(cg)'
        assert block.count(old)==1
        block=block.replace(old,f'sc.{field}')
    return s[:start]+block+s[end:]

def zero(s):
    left=s.index('            let rn_a = cross_vv(r_a, normal)',s.index('fn solve_position_constraints('))
    right=s.index('            let p = v_mul(normal, impulse)',left)
    return s[:left]+'''            // Pirate: zero correction yields +0 impulse for every effective mass.
            // Keep the impulse application below to preserve signed zeros.
            let impulse = if c_val == 0.0f32 {
                0.0f32
            } else {
                let rn_a = cross_vv(r_a, normal)
                let rn_b = cross_vv(r_b, normal)
                let k_val = m_a + m_b + i_a * rn_a * rn_a + i_b * rn_b * rn_b
                if k_val > 0.0f32 { (0.0f32 - c_val) / k_val } else { 0.0f32 }
            }
'''+s[right:]

def inline(s,name):
    old='fn '+name+'('
    assert s.count(old)==1
    return s.replace(old,'@inline\n'+old)

def same(s, both=False):
    start=s.index('fn solve_island(' if both else 'fn solve_position_constraints(')
    mid=s.index('            let qb = rotation_components(angle_b)',start)
    return s[:mid]+'''            // Pirate: coincident angles share the exact rotation pair, including signed zero.
            let qb = if angle_a.to_bits() == angle_b.to_bits() { qa } else { rotation_components(angle_b) }'''+s[mid+len('            let qb = rotation_components(angle_b)'):]

for variant in sys.argv[2:]:
    root=Path(sys.argv[1])/variant
    root.mkdir(parents=True,exist_ok=True)
    for source in src.glob('*.blood'): shutil.copy(source,root/source.name)
    s=base
    if 'scratch' in variant:s=scratch(s)
    if 'zero' in variant:s=zero(s)
    if 'same' in variant:s=same(s)
    if 'same2' in variant:s=same(s,True)
    if 'outer' in variant:s=inline(s,'solve_island')
    if 'inner' in variant:s=inline(s,'solve_position_constraints')
    if 'man' in variant:s=inline(inline(s,'position_solver_manifold_init'),'initialize_manifold')
    (root/'solver.blood').write_text(s)
