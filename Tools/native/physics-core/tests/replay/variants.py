from pathlib import Path
import sys, shutil
from textwrap import dedent, indent
src=Path(__file__).resolve().parents[2]
base=(src/'bvh.blood').read_text()
a=base.index("    let stack = [0u32; 64]",base.index("fn query_one("))
b=base.index("    let matches = 0u64",a)
c=base.index("    while true {",b)
d=base.index("        if overlap &&",c)
e=base.index("                let payload",d)
f=base.index("            } else if sp < QUERY_STACK_CAP",e)
g=base.index("        if sp == 0u32",f)
h=base.index("\n    matches\n",g)
bounds=base[c:d]
payload=indent(dedent(base[e:f]),'            ')
hit="""        let hit = overlap && (filter_mode != BVH_FILTER_HARD_ONLY || (tag & TAG_HAS_HARD) != 0u32)
        if hit && (tag & TAG_LEAF) != 0u32 {
"""+payload+"""        }
"""
for name in sys.argv[2:]:
    root=Path(sys.argv[1])/name
    root.mkdir(parents=True,exist_ok=True)
    for source in src.glob('*.blood'): shutil.copy(source,root/source.name)
    s=base
    if name in ('orig','control'): continue
    if name in ('sentinel','pred'):
        s=base[:a]+"""    let stack = [0u32; 65]
    stack[0] = node_count.to_u32()
    let sp = 0u32
    let idx = 0u32
"""+base[b:c]+bounds.replace('while true','while idx.to_u64() < node_count')
        if name=='sentinel':
            s+=base[d:g].replace("                stack[sp.to_u64()] = node.right_or_leaf\n                sp += 1u32", "                sp += 1u32\n                stack[sp.to_u64()] = node.right_or_leaf")+"""        idx = stack[sp.to_u64()]
        if sp > 0u32 {
            sp -= 1u32
        }
    }
"""
        if name=='pred':
            s+=hit+"""        let next = stack[sp.to_u64()]
        let descend = hit && (tag & TAG_LEAF) == 0u32 && sp < QUERY_STACK_CAP
        let right = if sp < QUERY_STACK_CAP { sp + 1u32 } else { sp }
        stack[right.to_u64()] = node.right_or_leaf
        idx = if descend { idx + 1u32 } else { next }
        sp = if descend { right } else if sp > 0u32 { sp - 1u32 } else { 0u32 }
    }
"""
        s+=base[h:]
    elif name in ('skip','mask','fold'):
        s=base[:a].replace('                tag: 0u32,','''                tag: if count <= 0x40000000u64 { (count.to_u32() - 1u32) << 2u32 } else { 0u32 },''').replace('tag: if ((left.tag | right.tag) & TAG_HAS_HARD) != 0u32 { TAG_HAS_HARD } else { 0u32 },','tag: node.tag | ((left.tag | right.tag) & TAG_HAS_HARD),')
        s+='    let idx = 0u64\n'+base[b:c]+bounds.replace('while true','while idx < node_count').replace('nodes.read_at(idx.to_u64())','nodes.read_at(idx)')
        body=hit
        compat="""            // Unthreaded trees use the rightmost leaf to locate the next sibling.
            let right = node.right_or_leaf.to_u64()
            while right > idx && right < node_count {
                idx = right
                let child = nodes.read_at(idx)
                if (child.tag & TAG_LEAF) != 0u32 {
                    break
                }
                right = child.right_or_leaf.to_u64()
            }
"""
        if name=='skip':
            s+=body.rstrip() + """ else if !hit && (tag & TAG_LEAF) == 0u32 {
            let descendants = (tag >> 2u32).to_u64() * 2u64
            if descendants != 0u64 {
                idx += descendants
            } else {
"""+indent(compat,'    ')+"""            }
        }
        idx += 1u64
    }
"""
        elif name=='mask':
            s+=body+"""        if (tag & 0xFFFFFFFDu32) == 0u32 && !hit {
"""+compat+"""        }
        idx += if hit { 1u64 } else { 1u64 + (tag >> 2u32).to_u64() * 2u64 }
    }
"""
        else:
            s+=body+"""        if !hit {
            idx += (tag >> 2u32).to_u64() * 2u64
            if (tag & 0xFFFFFFFDu32) == 0u32 {
"""+indent(compat,'    ')+"""            }
        }
        idx += 1u64
    }
"""
        s+=base[h:]
    else:raise ValueError(name)
    (root/'bvh.blood').write_text(s)
