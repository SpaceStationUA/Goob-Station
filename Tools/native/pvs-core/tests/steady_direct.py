# SPDX-License-Identifier: MIT
"""Runner-only soak on fixed addresses. Python never copies the output in the timed inner loop."""
import concurrent.futures, ctypes as C, statistics as st, struct, sys, time, threading, os
from pathlib import Path
import direct_stress as f
u64,u32,p,n=C.c_uint64,C.c_uint32,C.c_void_p,C.c_size_t
lib=C.CDLL(os.environ['PVS_CORE_LIB'])
lib.pvs_core_plan_direct.argtypes=[u64,u32,u64,u64,u32,u64,u32,p,n,p,n]
lib.pvs_core_plan_direct.restype=C.c_int64
lib.pvs_core_assemble_direct.argtypes=[u32,u32,u32,C.c_uint8,p,n,u64,u32,u64,u32,p,n,p,n]
lib.pvs_core_assemble_direct.restype=C.c_int64
lib.blood_thread_enter.restype=C.c_int32
lib.blood_thread_leave.restype=None
assert lib.pvs_core_abi_version()==3
slots=1<<17
max_slots=1<<20
meta=C.create_string_buffer(f.build_meta(),max_slots*16)
chunks,cont=f.build_chunks()
chunks=C.create_string_buffer(chunks)
contents=(u32*len(cont))(*cont)
fragments=C.create_string_buffer(bytes(range(160)))
table=C.create_string_buffer(128*16)
for i in range(128): struct.pack_into("<QII",table,16*i,C.addressof(fragments),160 if i%11 else 0,0)
ids=(C.c_int32*128)(*range(128))
delete=C.create_string_buffer(b'\x01')
players=C.create_string_buffer(b'\x01')
def memory(label):
    fields={}
    for line in Path('/proc/self/smaps_rollup').read_text().splitlines():
        if line.startswith(('Rss:','Anonymous:','Private_Dirty:','Pss:','Swap:')):
            fields[line.split(':',1)[0]]=int(line.split()[1])
    print('FfiMemory',label,fields,flush=True)
class Session:
    def __init__(self,tid,capacity):
        self.cfg=f.session_inputs(4 if tid%2==0 else 5)
        self.cfg['chunk_inputs']=self.cfg['chunk_inputs'][0:32+tid]
        payload=f.build_pack([self.cfg])
        self.buf=C.create_string_buffer(payload)
        self.data=C.create_string_buffer(struct.pack('<IIII',99,0,99,0)*f.N,capacity*16)
        self.ptr=(u64*1)(C.addressof(self.data))
        self.out=C.create_string_buffer(1024*256)
        self.wire=C.create_string_buffer(1024*64)
        self.args=[C.addressof(meta),capacity,C.addressof(self.ptr),C.addressof(chunks),f.CHUNKS,C.addressof(contents),f.N,C.addressof(self.buf),len(payload),C.addressof(self.out),C.sizeof(self.out)]
        self.fill=(99,100,42,0,C.addressof(delete),1,C.addressof(table),128,C.addressof(ids),128,C.addressof(players),1,C.addressof(self.wire),C.sizeof(self.wire))
        self.length=lib.pvs_core_plan_direct(*self.args)
        self.size=lib.pvs_core_assemble_direct(*self.fill)
        assert self.length>4 and self.size>0
        self.ref=C.string_at(self.out,self.length)
        self.wref=C.string_at(self.wire,self.size)
        assert struct.unpack_from('<I',self.ref,4)[0]>2500
        self.before=C.string_at(self.data,f.N*16)
    def work(self,count,send):
        plan=lib.pvs_core_plan_direct
        sendwire=lib.pvs_core_assemble_direct
        start=time.thread_time_ns()
        for i in range(count):
            if plan(*self.args)!=self.length:raise ValueError('plan length')
            if send and sendwire(*self.fill)!=self.size:raise ValueError('wire size')
        delta=(time.thread_time_ns()-start)/count
        assert C.string_at(self.out,self.length)==self.ref and C.string_at(self.wire,self.size)==self.wref
        assert C.string_at(self.data,f.N*16)==self.before
        return delta
def sparse():
    assert lib.blood_thread_enter()==0
    try:
        s=Session(0,max_slots)
        timing={i:[]for i in (65536,131072,262144,1048576)}
        for rnd in range(26):
            for cap in list(timing)[::(-1 if rnd%2 else 1)]:
                s.args[1]=cap
                elapsed=s.work(1200,False)
                if rnd>=2:timing[cap].append(elapsed)
        for cap,vals in timing.items():print('FfiCapacity',cap,'median_ns',round(st.median(vals),1),'samples',len(vals))
    finally:
        lib.blood_thread_leave()
threads=6
barrier=threading.Barrier(threads)
def run(tid):
    assert lib.blood_thread_enter()==0
    try:
        s=Session(tid,slots)
        for block in range(23):
            s.work(100 if block==0 else 10000,True)
            barrier.wait(90)
            if tid==0:memory((block*10000+100)*threads)
            barrier.wait(90)
        return struct.unpack_from('<I',s.ref,4)[0],s.length,s.size
    except BaseException:
        barrier.abort()
        raise
    finally:lib.blood_thread_leave()
memory('start')
with concurrent.futures.ThreadPoolExecutor(threads)as pool:
    print('FfiSamples',list(pool.map(run,range(threads))))
memory('workers_left')
sparse()
memory('end')
