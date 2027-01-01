from pathlib import Path
import sys, shutil
from textwrap import indent
src=Path(__file__).resolve().parents[2]
base=(src/'bvh.blood').read_text()
for name in sys.argv[2:]:
    root=Path(sys.argv[1])/name
    root.mkdir(parents=True,exist_ok=True)
    for source in src.glob('*.blood'): shutil.copy(source,root/source.name)
    s=base
    if name in ('orig','control'): continue
    if name in ('inline','dispatch','split','triple'):
        s=s.replace('fn query_one(', '@inline\nfn query_one(')
        if name!='inline':
            a=s.index('query_one(\n        nodes')
            b=s.index('\n\n    out_count.write',a)
            call=indent(s[a:b],'    ')
            collide='    '+call.lstrip().replace('a.filter_mode,','BVH_FILTER_SHOULD_COLLIDE,')
            hard='    '+call.lstrip().replace('a.filter_mode,','BVH_FILTER_HARD_ONLY,')
            none='    '+call.lstrip().replace('a.filter_mode,','BVH_FILTER_NONE,')
            if name=='split':
                dispatch='if a.filter_mode == BVH_FILTER_HARD_ONLY {\n    '+hard+'\n    } else if a.filter_mode == BVH_FILTER_NONE {\n    '+none+'\n    } else {\n    '+collide+'\n    }'
            elif name=='triple':
                dispatch='if a.filter_mode == BVH_FILTER_SHOULD_COLLIDE {\n    '+collide+'\n    } else if a.filter_mode == BVH_FILTER_NONE {\n    '+none+'\n    } else {\n    '+hard+'\n    }'
            else:
                dispatch='if a.filter_mode == BVH_FILTER_SHOULD_COLLIDE {\n    '+collide+'\n    } else {\n    '+call+'\n    }'
            s=s[:a]+dispatch+s[b:]
    elif name in ('lift','lift2','lift3'):
        a=s.index('    while true {',s.index('fn query_one('))
        b=s.index('        let filter_ok',a)
        c=s.index('        let overlap',b)
        d=s.index('            if (tag & TAG_LEAF)',c)
        lift="""    let ignore_layers = if filter_mode == BVH_FILTER_SHOULD_COLLIDE { 0u32 } else { 1u32 }
"""
        dynamic="""        let collision = (q_mask & node.layer) | (q_layer & node.mask)
        let pass_filter = if (collision | ignore_layers) != 0u32 { 1u32 } else { 0u32 }
"""
        cond=s[c:d]
        if name=='lift2':
            lift+="""    let allow_soft = if filter_mode == BVH_FILTER_HARD_ONLY { 0u32 } else { TAG_HAS_HARD }
"""
            cond=cond.replace('(filter_mode != BVH_FILTER_HARD_ONLY || (tag & TAG_HAS_HARD) != 0u32)','((tag | allow_soft) & TAG_HAS_HARD) != 0u32')
        if name=='lift3':
            lift+="""    let allow_soft = if filter_mode == BVH_FILTER_HARD_ONLY { 0u32 } else { 1u32 }
"""
            dynamic+="""        let pass_hard = (tag >> 1u32) | allow_soft
"""
            cond=cond.replace(' & pass_filter)',' & pass_filter & pass_hard)').replace('if overlap && (filter_mode != BVH_FILTER_HARD_ONLY || (tag & TAG_HAS_HARD) != 0u32)','if overlap')
        s=s[:a]+lift+s[a:b]+dynamic+cond+s[d:]
    elif name=='ordered':
        a=s.index('        if overlap &&',s.index('fn query_one('))
        b=s.index('                let payload',a)
        c=s.index('            } else if sp',b)
        d=s.index('        if sp ==',c)
        s=s[:a]+s[a:b].replace('if (tag & TAG_LEAF) != 0u32 {','if (tag & TAG_LEAF) == 0u32 && sp < QUERY_STACK_CAP {')+s[s.index('                // Pirate: left',c):s.index('            }\n        }',c)]+'            } else if (tag & TAG_LEAF) != 0u32 {\n'+s[b:c]+'            }\n        }\n'+s[d:]
    else:raise ValueError(name)
    (root/'bvh.blood').write_text(s)
