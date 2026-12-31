import re, pathlib, shutil
p=pathlib.Path('solver.blood').read_text()
def optimized(s):
 for data,kind in [('flags','LOAD'),('s.flags','SUPPLY')]:
  s=s.replace(f'({data} & {kind}_ENABLED) == 0u8 || ({data} & {kind}_PAUSED) != 0u8', f'({data} & ({kind}_ENABLED | {kind}_PAUSED)) != {kind}_ENABLED')
 s=s.replace('if (flags & LOAD_ENABLED) == 0u8 || desired == 0.0f32 || (flags & LOAD_PAUSED) != 0u8 {','if (flags & (LOAD_ENABLED | LOAD_PAUSED)) != LOAD_ENABLED || desired == 0.0f32 {')
 for kind in ['CHARGE','DISCHARGE']:
  pat=r'\(b.flags & BAT_ENABLED\) == 0u8\s*\|\| \(b.flags & BAT_CAN_'+kind+r'\) == 0u8\s*\|\| \(b.flags & BAT_PAUSED\) != 0u8'
  r=f'(b.flags & (BAT_ENABLED | BAT_CAN_{kind} | BAT_PAUSED)) != (BAT_ENABLED | BAT_CAN_{kind})'
  s,n=re.subn(pat,r,s)
  assert n==1
  pat=r'\(b.flags & BAT_ENABLED\) == 0u8\s*\|\| (b.desired_power == 0.0f32\s*\|\| )?\(b.flags & BAT_PAUSED\) != 0u8\s*\|\| \(b.flags & BAT_CAN_'+kind+r'\) == 0u8'
  s,n=re.subn(pat,r+(' || b.desired_power == 0.0f32' if kind=='CHARGE' else ''),s)
  assert n==1
 return s
def multiple(s):
 for i in (1,5):
  a=s.index("        for j in l_start..l_end {",s.index("// 2.%d "%i))
  b=s.index("\n        }",a)+10
  normal=s[a:b]
  body=normal.split('\n',1)[1].rsplit('\n',1)[0]
  body=body.replace('            if (','            if !((').replace(' {\n                continue\n            }\n            ',') {\n                ')+'\n            }'
  v='item'+str(i)
  loop='        let '+v+' = l_start\n        while '+v+' + 3u64 < l_end {\n'
  for k in range(4):
   l=body.replace('read_at(j)',f'read_at({v} + {k}u64)').replace('slot','slot'+str(k)).replace('flags =','f'+str(k)+' =').replace('(flags &','(f'+str(k)+' &').replace('let desired =','let d'+str(k)+' =').replace(' desired ==',' d'+str(k)+' ==').replace(' desired *',' d'+str(k)+' *')
   loop+=l+'\n'
  loop+='            '+v+' += 4u64\n        }\n'
  s=s[:a]+loop+normal.replace('l_start..l_end',v+'..l_end')+s[b:]
 return s
def boolean(s):
 s=s.replace('if (flags & (LOAD_ENABLED | LOAD_PAUSED)) != LOAD_ENABLED || desired == 0.0f32 {','if ((if (flags & (LOAD_ENABLED | LOAD_PAUSED)) == LOAD_ENABLED { 1u32 } else { 0u32 }) & (if desired != 0.0f32 { 1u32 } else { 0u32 })) == 0u32 {')
 return s
for name,v in [('base',p),('flags',optimized(p)),('four',multiple(optimized(p))),('both',boolean(optimized(p)))]:
 q=pathlib.Path('../power-'+name)
 q.mkdir(exist_ok=True)
 for f in pathlib.Path('.').glob('*.blood'):
  shutil.copyfile(f,q/f.name)
 (q/'solver.blood').write_text(v)
