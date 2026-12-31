from pathlib import Path
import sys, shutil, subprocess
src=Path(__file__).resolve().parents[2]
for name in sys.argv[2:]:
    root=Path(sys.argv[1])/name
    root.mkdir(parents=True,exist_ok=True)
    for source in src.glob('*.blood'):
        shutil.copy(source,root/source.name)
    if name in ('orig','control'):
        (root/'bvh.blood').write_bytes(subprocess.check_output(['git','show','cc952826d306d0c5f47b32407613ed8096670942:Tools/native/physics-core/bvh.blood']))
    if name in ("orig","control","candidate"): continue
    p=root/'bvh.blood'
    s=p.read_text()
    a=s.index("        let within_left")
    b=s.index("        let tag",a)
    c=s.index("        let filter_ok",b)
    d=s.index("        let pass_filter",c)
    e=s.index("        let overlap =",d)
    f=s.index("        if overlap",e)
    geom=s[a:b]
    flt=s[c:d]
    bounds='within_left & within_right & within_bottom & within_top'
    if name=='inverse':
        s=s[:a]+s[a:f].replace('{ 1u32 } else { 0u32 }','{ 0u32 } else { 1u32 }').replace(bounds+' & pass_filter) != 0u32',bounds.replace('&','|')+' | pass_filter) == 0u32')+s[f:]
    elif name=='contact':
        s=s[:c]+"""        let filter_ok = if filter_mode == BVH_FILTER_SHOULD_COLLIDE {
            ((q_mask & node.layer) | (q_layer & node.mask)) != 0u32
        } else if filter_mode == BVH_FILTER_HARD_ONLY {
            (tag & TAG_HAS_HARD) != 0u32
        } else {
            true
        }
"""+s[d:]
    elif name=='raw':
        s=s[:c]+"""        let filter_bits = if filter_mode == BVH_FILTER_HARD_ONLY {
            tag & TAG_HAS_HARD
        } else if filter_mode == BVH_FILTER_SHOULD_COLLIDE {
            (q_mask & node.layer) | (q_layer & node.mask)
        } else {
            1u32
        }
        let pass_filter = if filter_bits != 0u32 { 1u32 } else { 0u32 }
"""+s[e:]
    elif name=='guardhard':
        s=s[:c]+"""        let filter_ok = if filter_mode == BVH_FILTER_SHOULD_COLLIDE {
            ((q_mask & node.layer) | (q_layer & node.mask)) != 0u32
        } else {
            true
        }
"""+s[d:f]+"""        if overlap && (filter_mode != BVH_FILTER_HARD_ONLY || (tag & TAG_HAS_HARD) != 0u32) {
"""+s[f+len('        if overlap {\n'):]
    elif name=='sameorder':
        s=s.replace('if node.max_x >= q_min_x','if q_min_x <= node.max_x').replace('if node.max_y >= q_min_y','if q_min_y <= node.max_y')
    elif name=='maskgeom':
        s=s[:d]+"""        let overlap = filter_ok && (within_left & within_right & within_bottom & within_top) != 0u32
"""+s[f:]
    elif name=='simple':
        s=s[:d]+"""        let overlap = (within_left & within_right & within_bottom & within_top) != 0u32 && filter_ok
"""+s[f:]
    else: raise ValueError(name)
    p.write_text(s)
