# SPDX-License-Identifier: AGPL-3.0-or-later
import os,sys,ctypes as c,struct,time,random,statistics
from atmos_stress import RawMonstermosArgs, INVALID_SLOT, default_heats
labels="base early solver tail lazy".split()
rng=random.Random(100403)
map_name=sys.argv[1]
def lengths(n):
    return (64*n,4*n,4*n,n,n,16*n,64,4*n,16*n,n,4*n,n,4*n,4*n,4*n,4*n,4*n,4*n,n,8)
def read_inputs():
    with open(os.environ['ZONE_CAPTURE'],'rb') as d:
        while header:=d.read(4):
            n=struct.unpack('<I',header)[0]
            assert 0<n<=200,n
            arrs=[d.read(v) for v in lengths(n)[:7]]
            assert len(arrs[-1])==64
            yield n,arrs
def fake(w,h,kind):
    n=w*h
    a=[bytearray(v) for v in lengths(n)[:7]]
    for i in range(n):
        x,y=i%w,i//w
        total=rng.random()*225 if kind%5==0 else (420 if i<(1 if kind%5==1 else n//2) else 15 if kind%5==2 else 110)
        if kind%5==3:total=110
        if kind%5==4:total=110+(i%3)*0.4
        struct.pack_into('<ff',a[0],64*i,total*.8,total*.2)
        struct.pack_into('<f',a[1],4*i,250+rng.random()*200)
        struct.pack_into('<f',a[2],4*i,2500)
        a[3][i]=3 if kind%7==4 and i%7==1 else 1
        for j,(dx,dy) in enumerate(((0,1),(0,-1),(1,0),(-1,0))):
            valid=0<=x+dx<w and 0<=y+dy<h
            nb=i+dy*w+dx if valid else INVALID_SLOT
            if kind>=5 and i%13==1 and j==2:nb=INVALID_SLOT
            if kind>=10 and i%17==3 and j==0:nb=(i+1)%n
            if valid and not (kind>=5 and i%9==2 and j==1):a[4][i]|=1<<j
            struct.pack_into('<I',a[5],16*i+4*j,nb)
    if kind >= 60:
        for edge in range(n):
            a[4][edge] |= (rng.randrange(16) << 4)
            if kind >= 80 and rng.random()<0.3:
                a[4][edge] &= ~(1<<rng.randrange(4))
    a[6][:]=bytes(default_heats())
    return n,[bytes(v)for v in a]
def prepare(scene):
    n,a=scene
    chk=[b'\x9a'*16+data+b'\xc7'*16 for data in a+[b'\0'*v for v in lengths(n)[7:]]]
    bufs=[c.create_string_buffer(b,len(b))for b in chk]
    args=RawMonstermosArgs(*(c.addressof(v)+16 for v in bufs), n,1)
    return [bufs,chk,c.byref(args)]
def load(label):
    path=os.environ['ATMOS_CORE_LIB'] if label=='base' else os.path.join(os.environ['RUNNER_TEMP'],label,'libatmos_core.so')
    lib=c.CDLL(path)
    lib.atmos_core_equalize_zone.argtypes=[c.c_void_p]
    lib.atmos_core_equalize_zone.restype=c.c_int32
    return lib.atmos_core_equalize_zone
libs=[load(label)for label in labels]
cases=list(read_inputs())
print("EqualizeInputs",map_name,len(cases),sum(n for n,_ in cases),max([n for n,_ in cases] or [0]))
shapes=[fake(w,h,i)for w,h in ((1,1),(2,3),(3,3),(4,6),(10,10),(20,10),(200,1))for i in range(100)]
def verify(inputs):
    total=0
    for index,scene in enumerate(inputs):
        for lid,solve in enumerate(libs):
            bufs,original,ptr=prepare(scene)
            assert solve(ptr)==0,(index,labels[lid])
            output=[v.raw for v in bufs]
            for j,x in enumerate(output):
                assert x[:16]==original[j][:16] and x[-16:]==original[j][-16:]
                if lid>0:assert x==baseline[j],(labels[lid],index,scene[0],j)
            if lid==0:
                baseline=output
                total+=sum(len(x)-32 for x in output)
    print("EqualizeMatches",map_name,len(inputs),total,"variants",len(libs))
verify(cases)
verify(shapes)
def run(label,inputs):
    if not inputs:return
    order=list(range(len(libs)))
    if len(inputs)>650:inputs=rng.sample(inputs,650)
    scenes=[prepare(e) for e in inputs]
    repeat=max(1,min(50,800//len(scenes)))
    for r in range(-3,36):
        rng.shuffle(order)
        rng.shuffle(scenes)
        for lid in order:
            solve=libs[lid]
            elapsed=0
            for _ in range(repeat):
                for bufs,orig,ptr in scenes:
                    for j in (0,1,3):bufs[j].raw=orig[j]
                stamp=time.thread_time_ns()
                for _,_,ptr in scenes:
                    if solve(ptr)!=0:raise RuntimeError(labels[lid])
                elapsed+=time.thread_time_ns()-stamp
            if r>=0:print('ZoneCost',map_name,label,r,labels[lid],round(elapsed/1000/repeat/len(scenes),5))
run('live',cases)
run('large',[q for q in cases if q[0]>=100])
if map_name=='delta':
    run('synthetic',[q for q in shapes if q[0]>=100])
    run('tiny',[q for q in shapes if q[0]<=24])
