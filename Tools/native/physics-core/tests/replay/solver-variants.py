from pathlib import Path
import sys, shutil

src=Path(__file__).resolve().parents[2]
base=(src/'solver.blood').read_text()
a=base.index("                if stable\n")
b=base.index(" {\n                    ci2 += 1u64",a)
condition=base[a:b]
items=[x.strip().split(" == ") for x in condition.split("&&")[1:]]
assert len(items)==10 and all(len(x)==2 for x in items)
xor="                let bits_changed = "+'\n                    | '.join('('+l+' ^ '+r+')' for l,r in items)+'\n                if bits_changed == 0u32'
skip=condition.replace("if stable\n                    && prior.","if prior.")
stores="""let impulses = std.ffi.MutPtr.from_raw<f32>(a.scratch_contacts_ptr)
                let field = ci2 * 38u64
                impulses.write_at(field + 15u64, mut_sc.point0_normal_impulse)
                impulses.write_at(field + 16u64, mut_sc.point0_tangent_impulse)
                impulses.write_at(field + 24u64, mut_sc.point1_normal_impulse)
                impulses.write_at(field + 25u64, mut_sc.point1_tangent_impulse)"""
def finite(s,bits):
    helper = """fn non_finite(x: f32) -> u32 {
    if std.f32.is_finite(x) { 0u32 } else { 1u32 }
}

"""
    if bits: helper=helper.replace("if std.f32.is_finite(x) { 0u32 } else { 1u32 }","((x.to_bits() & 0x7f800000u32) + 0x00800000u32) & 0x80000000u32")
    for key in ['body_pos_x','c_inv_mass_a']:
        start=s.index('            if !std.f32.is_finite('+key+'.read_at(')
        end=s.index(' {', start)
        expr=s[start:end].replace("!std.f32.is_finite","non_finite").replace("||","|")
        expr=expr.replace("            if ", "            let invalid_"+key+" = ")
        s=s[:start]+expr+"\n            if invalid_"+key+" != 0u32"+s[end:]
    return s.replace("fn validate_solve_args(",helper+"fn validate_solve_args(")

for name in sys.argv[2:]:
    root=Path(sys.argv[1])/name
    root.mkdir(parents=True,exist_ok=True)
    for source in src.glob('*.blood'): shutil.copy(source,root/source.name)
    s=base
    if name.startswith('valid'): s=finite(s,'bits' in name)
    if name.startswith('skip'): s=s.replace(condition,skip)
    if name.startswith('xor'): s=s.replace(condition,xor)
    if name.endswith('store'): s=s.replace('scratch.write_at(ci2, mut_sc)',stores)
    (root/'solver.blood').write_text(s)
