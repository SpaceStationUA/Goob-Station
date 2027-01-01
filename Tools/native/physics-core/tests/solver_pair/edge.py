import ctypes as C
from pathlib import Path
import sys
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
import physics_stress as ps
libs=[ps.load_lib(p) for p in sys.argv[1:]]
for lib in libs:
    assert lib.physics_core_thread_enter()==0
totals={}

def check(w,kw=None):
    memory=ps.NativeWorld(w)
    args=memory.build_args(**(kw or {}))
    C.memset(C.addressof(memory.scratch),0xa5,C.sizeof(memory.scratch))
    before=memory.snapshot_bytes()
    scratch=bytes(memory.scratch)
    for i,lib in enumerate(libs):
        for key,p in memory.bufs.items():
            C.memmove(C.addressof(p),before[key],len(before[key]))
        C.memmove(C.addressof(memory.scratch),scratch,len(scratch))
        rc=lib.physics_core_solve_islands(C.byref(args))
        assert not lib.physics_core_last_trap_code()
        after=(rc,memory.snapshot_bytes(),bytes(memory.scratch))
        if rc: assert after[1:]==(before,scratch)
        if not i:
            expected=after
            totals[rc]=totals.get(rc,0)+1
        else:
            assert expected==after,(i,rc,kw)
for seed in range(1,41):
    for typ in (ps.MANIFOLD_FACE_A,ps.MANIFOLD_FACE_B):
        for count in (1,2):
            for warm in (0,1):
                world=ps.make_face_world(typ,count,seed,warm)
                check(world)
                world["body_lin_vel_x"][0]=-0.0
                world["body_lin_vel_y"][-1]=0.
                check(world)
    for n in (1,2,4,8,12,16):
        world=ps.make_multi_island_world(6,3+(seed%7),n,seed%7)
        world['cfg']['velocity_iterations']=seed%10
        for i in range(len(world['c_tangent_speed'])):
            world['c_tangent_speed'][i]=(-1 if i%2 else 1)*seed/20
        check(world)
        check(world,dict(isl_start=1,isl_end=5))
    check(ps.make_circle_contact_world(seed=seed))
    for key,bad in [('body_angle',float('nan')),('body_lin_vel_y',float('inf')),('c_point_count',3),('c_manifold_type',0),('c_index_a',999)]:
        world=ps.make_face_world(ps.MANIFOLD_FACE_B,2,seed)
        world[key][0]=bad
        check(world)
    for overrides in [{'scratch_contact_cap':0},{'total_bodies':0},{'island_end':2},{'frame_time':float('nan')}]:
        check(ps.make_circle_contact_world(seed=seed),dict(overrides=overrides))
for key,dtype in [*ps.BODY_CTYPE.items(),*ps.CONTACT_CTYPE.items()]:
    if dtype!=C.c_float or key.startswith("out_"): continue
    for bad in (float('inf'),-float('inf'),float('nan')):
        world=ps.make_face_world(ps.MANIFOLD_FACE_A,2)
        world[key][0]=bad
        check(world)
check(ps.make_finalise_world())
check(ps.make_sleep_lone_world())
check(ps.make_lone_world())
assert all(totals.get(k,0) for k in (-1,0,2))
print("SOLVER_EDGE_PARITY statuses",totals,"all byte outputs and scratch identical, zero mutation on fallback/invalid")
for vals in [(0.0, -0.0), (-0.0, 0.0), (-0.0,-0.0), (0.25, 0.25), (-1.5,-1.5), (3.14,3.14), (0.25,0.25000003)]:
    for warm in (0,1):
        for count in (1,2):
            for typ in (ps.MANIFOLD_FACE_A,ps.MANIFOLD_FACE_B):
                world=ps.make_face_world(typ,count,5,warm)
                world["body_angle"][:2]=vals
                check(world)
                world['cfg']['baumgarte']=-0.0
                check(world)
                world['cfg']['baumgarte']=0.0
                check(world)
print("SOLVER_EXTRA_PARITY total statuses including signed-zero and angle checks",totals)
