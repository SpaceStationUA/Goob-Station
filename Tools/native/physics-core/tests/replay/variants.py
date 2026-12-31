from pathlib import Path
from textwrap import dedent, indent
import sys, shutil

src = Path(__file__).resolve().parents[2]
file = (src/'bvh.blood').read_text()
a = file.index("        let overlap =",file.index("fn query_one("))
b = file.index("                if (tag & TAG_LEAF)",a)
old = file[a:b]
plain = dedent(old[:old.index("        if overlap")])
original_filter = dedent(old[old.index("            let tag"):old.index("            if filter_ok")]).strip() + '\n'
mask = original_filter.replace("((q_mask & node.layer) != 0u32) || ((q_layer & node.mask) != 0u32)", "((q_mask & node.layer) | (q_layer & node.mask)) != 0u32")
assert mask!=original_filter
full = """let within_left = if node.min_x <= q_max_x { 1u32 } else { 0u32 }
let within_bottom = if node.min_y <= q_max_y { 1u32 } else { 0u32 }
let within_right = if node.max_x >= q_min_x { 1u32 } else { 0u32 }
let within_top = if node.max_y >= q_min_y { 1u32 } else { 0u32 }
let overlap = (within_left & within_right & within_bottom & within_top) != 0u32
"""
def before(geometry, flt):
    return indent(geometry + 'if overlap {\n' + indent(flt+'if filter_ok {\n','    '),'        ')
def after(geometry, flt):
    return indent(flt + 'if filter_ok {\n' + indent(geometry+'if overlap {\n','    '),'        ')
fused = full[:full.index("let overlap")] + mask + """let pass_filter = if filter_ok { 1u32 } else { 0u32 }
let overlap = (within_left & within_right & within_bottom & within_top & pass_filter) != 0u32
if overlap {
"""
versions = {
    'orig': old,
    'four': before(full, original_filter),
    'maskfirst': after(plain,mask),
    'maskfour': after(full,mask),
    'maskonly': before(plain,mask),
    'fourmask': before(full,mask),
    'fused': indent(fused, '        '),
    'control': old,
}
for name in sys.argv[2:]:
    root=Path(sys.argv[1])/name
    root.mkdir(parents=True,exist_ok=True)
    for source in src.glob('*.blood'): shutil.copy(source,root/source.name)
    result=file[:a]+versions[name]+file[b:]
    if name=='fused':
        tail=file.index('            }\n        }\n        if sp == 0u32',b)
        result=file[:a]+versions[name]+indent(dedent(file[b:tail]),'            ')+file[tail+14:]
    (root/'bvh.blood').write_text(result)
