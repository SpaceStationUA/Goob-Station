#!/usr/bin/env python3
"""ABI layout, numeric parity, validation, and concurrency tests for libatmos_core."""
import ctypes
import math
import sys
import threading

GAS_COUNT = 14
GAS_STRIDE = 16
TICK_FLAG_VALIDATE_INDICES = 1
TICK_FLAG_LINDA_ACTIVATIONS = 2
INVALID_SLOT = 0xFFFFFFFF

TILE_HAS_AIR = 1
TILE_IMMUTABLE = 2
TILE_SPACE = 4
TILE_EXCITED = 8
TILE_MODIFIED = 16
TILE_NEEDS_REACT = 32
TILE_ACTIVATED = 64
TILE_DEACTIVATED = 128

GROUP_RESET_COOLDOWNS = 1
GROUP_RESET_DISMANTLE = 2
GROUP_MERGED = 4


class RawDeltaPressureEntry(ctypes.Structure):
    _fields_ = [
        ("t0", ctypes.c_uint32),
        ("t1", ctypes.c_uint32),
        ("t2", ctypes.c_uint32),
        ("t3", ctypes.c_uint32),
        ("center_slot", ctypes.c_uint32),
        ("min_pressure", ctypes.c_float),
        ("min_pressure_delta", ctypes.c_float),
        ("entity_index", ctypes.c_uint32),
        ("air_blocked_dir", ctypes.c_uint8),
        ("no_air_when_blocked", ctypes.c_uint8),
        ("is_taking_damage", ctypes.c_uint8),
        ("_pad", ctypes.c_uint8),
    ]


class RawDeltaPressureOut(ctypes.Structure):
    _fields_ = [
        ("entity_index", ctypes.c_uint32),
        ("max_pressure", ctypes.c_float),
        ("max_delta", ctypes.c_float),
    ]


class RawDeltaPressureArgs(ctypes.Structure):
    _fields_ = [
        ("tile_pressures_ptr", ctypes.c_uint64),
        ("entries_ptr", ctypes.c_uint64),
        ("out_candidates_ptr", ctypes.c_uint64),
        ("out_count_ptr", ctypes.c_uint64),
        ("tile_count", ctypes.c_uint32),
        ("entry_count", ctypes.c_uint32),
        ("out_cap", ctypes.c_uint32),
        ("flags", ctypes.c_uint32),
    ]


class RawReactionHeader(ctypes.Structure):
    _fields_ = [
        ("min_temp", ctypes.c_float),
        ("max_temp", ctypes.c_float),
        ("min_energy", ctypes.c_float),
        ("_pad", ctypes.c_uint32),
    ]


class RawLindaArgs(ctypes.Structure):
    _fields_ = [
        ("moles_ptr", ctypes.c_uint64),
        ("archived_moles_ptr", ctypes.c_uint64),
        ("temp_ptr", ctypes.c_uint64),
        ("archived_temp_ptr", ctypes.c_uint64),
        ("vol_ptr", ctypes.c_uint64),
        ("tile_flags_ptr", ctypes.c_uint64),
        ("adj_bits_ptr", ctypes.c_uint64),
        ("adj_slots_ptr", ctypes.c_uint64),
        ("current_cycle_ptr", ctypes.c_uint64),
        ("archived_cycle_ptr", ctypes.c_uint64),
        ("last_share_ptr", ctypes.c_uint64),
        ("group_id_ptr", ctypes.c_uint64),
        ("group_parent_ptr", ctypes.c_uint64),
        ("group_size_ptr", ctypes.c_uint64),
        ("group_flags_ptr", ctypes.c_uint64),
        ("pressure_diff_ptr", ctypes.c_uint64),
        ("pressure_dir_ptr", ctypes.c_uint64),
        ("specific_heats_ptr", ctypes.c_uint64),
        ("reactions_ptr", ctypes.c_uint64),
        ("reaction_min_reqs_ptr", ctypes.c_uint64),
        ("out_react_tiles_ptr", ctypes.c_uint64),
        ("out_counts_ptr", ctypes.c_uint64),
        ("active_slots_ptr", ctypes.c_uint64),
        ("tile_count", ctypes.c_uint32),
        ("active_count", ctypes.c_uint32),
        ("group_count", ctypes.c_uint32),
        ("max_groups", ctypes.c_uint32),
        ("reaction_count", ctypes.c_uint32),
        ("fire_count", ctypes.c_int32),
        ("monstermos_eq", ctypes.c_uint8),
        ("excited_groups", ctypes.c_uint8),
        ("superconduction", ctypes.c_uint8),
        ("_pad0", ctypes.c_uint8),
        ("flags", ctypes.c_uint32),
    ]


class RawMonstermosArgs(ctypes.Structure):
    _fields_ = [
        ("moles_ptr", ctypes.c_uint64),
        ("temp_ptr", ctypes.c_uint64),
        ("vol_ptr", ctypes.c_uint64),
        ("tile_flags_ptr", ctypes.c_uint64),
        ("adj_bits_ptr", ctypes.c_uint64),
        ("adj_slots_ptr", ctypes.c_uint64),
        ("specific_heats_ptr", ctypes.c_uint64),
        ("mole_delta_ptr", ctypes.c_uint64),
        ("transfer_dirs_ptr", ctypes.c_uint64),
        ("fast_done_ptr", ctypes.c_uint64),
        ("slow_cycle_ptr", ctypes.c_uint64),
        ("cur_dir_ptr", ctypes.c_uint64),
        ("cur_amt_ptr", ctypes.c_uint64),
        ("giver_buf_ptr", ctypes.c_uint64),
        ("taker_buf_ptr", ctypes.c_uint64),
        ("queue_buf_ptr", ctypes.c_uint64),
        ("sort_idx_ptr", ctypes.c_uint64),
        ("pressure_diff_ptr", ctypes.c_uint64),
        ("pressure_dir_ptr", ctypes.c_uint64),
        ("out_counts_ptr", ctypes.c_uint64),
        ("tile_count", ctypes.c_uint32),
        ("flags", ctypes.c_uint32),
    ]


def addr(arr):
    return ctypes.addressof(arr)


def close(a, b, tol=1e-3):
    assert abs(a - b) <= tol, f"expected {b}, got {a} (diff={abs(a - b)})"


def default_heats():
    vals = [20.0] * GAS_STRIDE
    vals[1] = 20.0
    vals[3] = 200.0
    return (ctypes.c_float * GAS_STRIDE)(*vals)


def test_delta_pressure(lib):
    pressures = (ctypes.c_float * 5)(100.0, 200.0, 100.0, 500.0, 300.0)
    entries = (RawDeltaPressureEntry * 3)(
        # North/South differ by 100, East/West by 400. Absolute pressure also exceeds 450.
        RawDeltaPressureEntry(0, 1, 2, 3, INVALID_SLOT, 450.0, 999.0, 10, 15, 1, 0, 0),
        # Directional window blocking only North (bit 0 = 1): p1,p2,p3 replaced by center (300) -> N/S = 200, E/W = 0
        RawDeltaPressureEntry(0, 1, 2, 3, 4, 999.0, 150.0, 11, 1, 0, 0, 0),
        # Balanced opposite sides (N=S=100, E=W=500) must not trigger damage.
        RawDeltaPressureEntry(0, 2, 3, 3, INVALID_SLOT, 999.0, 150.0, 12, 15, 1, 0, 0),
    )
    out = (RawDeltaPressureOut * 3)()
    cnt = (ctypes.c_uint32 * 1)()
    args = RawDeltaPressureArgs(addr(pressures), addr(entries), addr(out), addr(cnt), 5, 3, 3, TICK_FLAG_VALIDATE_INDICES)
    assert lib.atmos_core_delta_pressure(ctypes.byref(args)) == 0
    assert cnt[0] == 2
    assert out[0].entity_index == 10
    close(out[0].max_pressure, 500.0)
    close(out[0].max_delta, 400.0)
    assert out[1].entity_index == 11
    close(out[1].max_pressure, 300.0)
    close(out[1].max_delta, 200.0)

    # Bad index returns -1 with zero mutations.
    cnt[0] = 77
    bad_entries = (RawDeltaPressureEntry * 1)(RawDeltaPressureEntry(99, 0, 0, 0, INVALID_SLOT, 0.0, 0.0, 0, 15, 1, 0, 0))
    bad_args = RawDeltaPressureArgs(addr(pressures), addr(bad_entries), addr(out), addr(cnt), 5, 1, 1, TICK_FLAG_VALIDATE_INDICES)
    assert lib.atmos_core_delta_pressure(ctypes.byref(bad_args)) == -1
    assert cnt[0] == 77

    # flags=0 parity + header check still active.
    cnt[0] = 0
    args_fast = RawDeltaPressureArgs(addr(pressures), addr(entries), addr(out), addr(cnt), 5, 3, 3, 0)
    assert lib.atmos_core_delta_pressure(ctypes.byref(args_fast)) == 0
    assert cnt[0] == 2
    bad_hdr = RawDeltaPressureArgs(0, addr(entries), addr(out), addr(cnt), 5, 3, 3, 0)
    assert lib.atmos_core_delta_pressure(ctypes.byref(bad_hdr)) == -1


def test_linda_share_group_and_reaction(lib, flags=TICK_FLAG_VALIDATE_INDICES, monstermos=True):
    n = 2
    moles = (ctypes.c_float * (n * GAS_STRIDE))()
    moles[0] = 100.0  # tile 0 O2
    moles[3] = 50.0   # tile 0 Plasma
    moles[GAS_STRIDE + 0] = 20.0  # tile 1 O2
    arch_moles = (ctypes.c_float * (n * GAS_STRIDE))()
    temp = (ctypes.c_float * n)(500.0, 293.15)
    arch_temp = (ctypes.c_float * n)(0.0, 0.0)
    vol = (ctypes.c_float * n)(2500.0, 2500.0)
    tflags = (ctypes.c_uint8 * n)(TILE_HAS_AIR | TILE_EXCITED, TILE_HAS_AIR)
    adj_bits = (ctypes.c_uint8 * n)(4, 8)  # 0->East(2), 1->West(3)
    adj_slots = (ctypes.c_uint32 * (n * 4))(
        INVALID_SLOT, INVALID_SLOT, 1, INVALID_SLOT,
        INVALID_SLOT, INVALID_SLOT, INVALID_SLOT, 0,
    )
    cur_cyc = (ctypes.c_int32 * n)(0, 0)
    arch_cyc = (ctypes.c_int32 * n)(0, 0)
    last_share = (ctypes.c_float * n)(0.0, 0.0)
    gid = (ctypes.c_int32 * n)(-1, -1)
    gparent = (ctypes.c_int32 * 8)()
    gsize = (ctypes.c_int32 * 8)()
    gflags = (ctypes.c_uint8 * 8)()
    pdiff = (ctypes.c_float * n)(0.0, 0.0)
    pdir = (ctypes.c_uint8 * n)(0, 0)
    heats = default_heats()
    rx_hdr = (RawReactionHeader * 1)(RawReactionHeader(373.149, 1e9, 0.0, 0))
    rx_reqs = (ctypes.c_float * GAS_STRIDE)()
    rx_reqs[0] = 0.01
    rx_reqs[3] = 0.01
    out_react = (ctypes.c_uint32 * n)()
    out_cnt = (ctypes.c_uint32 * 4)()
    active = (ctypes.c_uint32 * 1)(0)

    args = RawLindaArgs(
        addr(moles), addr(arch_moles), addr(temp), addr(arch_temp), addr(vol),
        addr(tflags), addr(adj_bits), addr(adj_slots), addr(cur_cyc), addr(arch_cyc),
        addr(last_share), addr(gid), addr(gparent), addr(gsize), addr(gflags),
        addr(pdiff), addr(pdir), addr(heats), addr(rx_hdr), addr(rx_reqs),
        addr(out_react), addr(out_cnt), addr(active),
        n, 1, 0, 8, 1, 5, int(monstermos), 1, 0, 0, flags,
    )
    assert lib.atmos_core_linda_step(ctypes.byref(args)) == 0
    # Mass conservation
    close(moles[0] + moles[GAS_STRIDE + 0], 120.0)
    close(moles[3] + moles[GAS_STRIDE + 3], 50.0)
    assert moles[0] < 100.0 and moles[GAS_STRIDE + 0] > 20.0
    assert (tflags[1] & TILE_ACTIVATED) != 0
    assert list(adj_bits) == ([0x44, 8] if flags & TICK_FLAG_LINDA_ACTIVATIONS else [4, 8])
    assert out_cnt[1] == 1 and out_react[0] == 0
    assert out_cnt[2] == 1  # one new excited group
    assert gid[0] == 0 and gid[1] == 0
    assert gsize[0] == 2
    assert (gflags[0] & GROUP_RESET_COOLDOWNS) != 0
    # Pirate: LINDA only writes pressure when Monstermos is disabled.
    if monstermos:
        assert out_cnt[3] == 0 and list(pdiff) == [0, 0] and list(pdir) == [0, 0]
    else:
        assert out_cnt[3] == 1 and pdiff[0] > 0 and pdiff[1] == 0 and list(pdir) == [4, 0]
    return list(moles), list(temp), list(out_cnt)


def test_linda_reaction_energy(lib, trace_gas=False):
    # Isolated tiles below, at and above the energy or gas threshold.
    n = 4
    moles = (ctypes.c_float * (n * GAS_STRIDE))()
    for i in range(n):
        moles[i * GAS_STRIDE] = 2 if trace_gas else i
        if trace_gas:
            # Adjacent float32 values on either side of 0.5.
            moles[i * GAS_STRIDE + GAS_COUNT - 1] = (0, 0.5 - 2**-25, 0.5, 0.5 + 2**-24)[i]
    arch_moles = (ctypes.c_float * len(moles))()
    temp = (ctypes.c_float * n)(*[300.0] * n)
    arch_temp = (ctypes.c_float * n)()
    vol = (ctypes.c_float * n)(*[2500.0] * n)
    tflags = (ctypes.c_uint8 * n)(*[TILE_HAS_AIR] * n)
    adj_bits = (ctypes.c_uint8 * n)()
    adj_slots = (ctypes.c_uint32 * (n * 4))(*[INVALID_SLOT] * (n * 4))
    cur, archived = (ctypes.c_int32 * n)(), (ctypes.c_int32 * n)()
    last, pressure = (ctypes.c_float * n)(), (ctypes.c_float * n)()
    direction = (ctypes.c_uint8 * n)()
    heats = (ctypes.c_float * GAS_STRIDE)(20.0)
    reactions = (RawReactionHeader * 3)(
        RawReactionHeader(300, 300, 0, 0),       # missing gas
        RawReactionHeader(300, 300, 20000, 0),   # insufficient energy
        RawReactionHeader(300, 300, 12000, 0),   # inclusive threshold
    )
    reqs = (ctypes.c_float * (3 * GAS_STRIDE))()
    reqs[3] = 1
    if trace_gas:
        # Pirate: the last rule has the lowest threshold and needs the last gas slot.
        reqs[GAS_STRIDE + 4] = 2
        reqs[2 * GAS_STRIDE + GAS_COUNT - 1] = 0.5
    output, counts = (ctypes.c_uint32 * n)(), (ctypes.c_uint32 * 4)()
    active = (ctypes.c_uint32 * n)(*range(n))
    args = RawLindaArgs(
        addr(moles), addr(arch_moles), addr(temp), addr(arch_temp), addr(vol),
        addr(tflags), addr(adj_bits), addr(adj_slots), addr(cur), addr(archived),
        addr(last), 0, 0, 0, 0, addr(pressure), addr(direction), addr(heats),
        addr(reactions), addr(reqs), addr(output), addr(counts), addr(active),
        n, n, 0, 0, 3, 5, 1, 0, 0, 0, TICK_FLAG_VALIDATE_INDICES,
    )
    assert lib.atmos_core_linda_step(ctypes.byref(args)) == 0
    assert output[:counts[1]] == [2, 3]
    assert [i for i in range(n) if tflags[i] & TILE_NEEDS_REACT] == [2, 3]
    print("LINDA gas and energy thresholds OK")


def test_equalize_zone(lib, n=12, flags=TICK_FLAG_VALIDATE_INDICES, barrier=None):
    moles = (ctypes.c_float * (n * GAS_STRIDE))()
    temp = (ctypes.c_float * n)()
    vol = (ctypes.c_float * n)()
    tflags = (ctypes.c_uint8 * n)()
    adj_bits = (ctypes.c_uint8 * n)()
    adj_slots = (ctypes.c_uint32 * (n * 4))(*([INVALID_SLOT] * (n * 4)))

    # Chain of n tiles with big pressure gradient (exercises fast/slow paths).
    init_total = 0.0
    for i in range(n):
        amt = 300.0 if i < n // 2 else 50.0
        moles[i * GAS_STRIDE + 0] = amt * 0.21
        moles[i * GAS_STRIDE + 1] = amt * 0.79
        init_total += amt
        temp[i] = 400.0 if i < n // 2 else 280.0
        vol[i] = 2500.0
        tflags[i] = TILE_HAS_AIR
        bits = 0
        if i + 1 < n:
            bits |= 4  # East (2)
            adj_slots[i * 4 + 2] = i + 1
        if i > 0:
            bits |= 8  # West (3)
            adj_slots[i * 4 + 3] = i - 1
        adj_bits[i] = bits

    # Pirate: open in only one direction, or pointing at a different tile on the way back.
    if barrier == "bit":
        adj_bits[n // 2] &= ~8
    elif barrier == "slot":
        adj_slots[(n // 2) * 4 + 3] = n // 2

    heats = default_heats()
    md = (ctypes.c_float * n)()
    tdirs = (ctypes.c_float * (n * 4))()
    fdone = (ctypes.c_uint8 * n)(*([0xa5] * n))
    sc = (ctypes.c_int32 * n)()
    cd = (ctypes.c_uint8 * n)()
    ca = (ctypes.c_float * n)()
    gb = (ctypes.c_uint32 * n)()
    tb = (ctypes.c_uint32 * n)()
    qb = (ctypes.c_uint32 * n)()
    sidx = (ctypes.c_uint32 * n)()
    pdiff = (ctypes.c_float * n)()
    pdir = (ctypes.c_uint8 * n)()
    out_cnt = (ctypes.c_uint32 * 2)()

    args = RawMonstermosArgs(
        addr(moles), addr(temp), addr(vol), addr(tflags), addr(adj_bits), addr(adj_slots),
        addr(heats), addr(md), addr(tdirs), addr(fdone), addr(sc), addr(cd), addr(ca),
        addr(gb), addr(tb), addr(qb), addr(sidx), addr(pdiff), addr(pdir), addr(out_cnt),
        n, flags,
    )
    assert lib.atmos_core_equalize_zone(ctypes.byref(args)) == 0
    # The temporary neighbor mask must not leak through the scratch ABI.
    sorted_zone = (1 << (n // 2)) > n
    assert list(fdone) == [int(sorted_zone)] * n
    final_total = sum(moles[i * GAS_STRIDE + g] for i in range(n) for g in range(GAS_COUNT))
    close(final_total, init_total, tol=0.1)
    if barrier:
        left = sum(moles[i * GAS_STRIDE + g] for i in range(n // 2) for g in range(GAS_COUNT))
        close(left, 300.0 * (n // 2), tol=0.1)
        return list(moles), list(temp)
    target = init_total / n
    for i in range(n):
        tm = sum(moles[i * GAS_STRIDE + g] for g in range(GAS_COUNT))
        close(tm, target, tol=0.5)
    return list(moles), list(temp)


def test_concurrency(lib, enter_rt):
    has_enter = hasattr(lib, "blood_thread_enter") and hasattr(lib, "blood_thread_leave")
    errors = []

    def worker(_tid):
        try:
            if enter_rt and has_enter:
                lib.blood_thread_enter()
            try:
                for _ in range(50):
                    test_delta_pressure(lib)
                    test_linda_share_group_and_reaction(lib, flags=0)
                    test_equalize_zone(lib, n=12, flags=0)
            finally:
                if enter_rt and has_enter:
                    lib.blood_thread_leave()
        except Exception as ex:
            errors.append(ex)

    threads = [threading.Thread(target=worker, args=(i,)) for i in range(8)]
    for t in threads:
        t.start()
    for t in threads:
        t.join()
    assert not errors, f"concurrency errors: {errors}"


def main():
    lib_path = sys.argv[1]
    lib = ctypes.CDLL(lib_path)
    # CI builds prefix the runtime symbols. Standalone builds use Blood's defaults.
    if hasattr(lib, "atmos_core_thread_enter"):
        lib.blood_thread_enter = lib.atmos_core_thread_enter
        lib.blood_thread_leave = lib.atmos_core_thread_leave
    lib.blood_thread_enter.restype = ctypes.c_int32
    lib.blood_thread_leave.restype = None
    lib.atmos_core_abi_version.argtypes = []
    lib.atmos_core_abi_version.restype = ctypes.c_uint32
    lib.atmos_core_delta_pressure.argtypes = [ctypes.c_void_p]
    lib.atmos_core_delta_pressure.restype = ctypes.c_int32
    lib.atmos_core_linda_step.argtypes = [ctypes.c_void_p]
    lib.atmos_core_linda_step.restype = ctypes.c_int32
    lib.atmos_core_equalize_zone.argtypes = [ctypes.c_void_p]
    lib.atmos_core_equalize_zone.restype = ctypes.c_int32

    assert lib.atmos_core_abi_version() == 1
    assert ctypes.sizeof(RawDeltaPressureEntry) == 36, ctypes.sizeof(RawDeltaPressureEntry)
    assert ctypes.sizeof(RawDeltaPressureOut) == 12, ctypes.sizeof(RawDeltaPressureOut)
    assert ctypes.sizeof(RawDeltaPressureArgs) == 48, ctypes.sizeof(RawDeltaPressureArgs)
    assert ctypes.sizeof(RawReactionHeader) == 16, ctypes.sizeof(RawReactionHeader)
    assert ctypes.sizeof(RawLindaArgs) == 216, ctypes.sizeof(RawLindaArgs)
    assert ctypes.sizeof(RawMonstermosArgs) == 168, ctypes.sizeof(RawMonstermosArgs)

    test_delta_pressure(lib)
    test_linda_reaction_energy(lib)
    test_linda_reaction_energy(lib, trace_gas=True)
    l1 = test_linda_share_group_and_reaction(lib, flags=TICK_FLAG_VALIDATE_INDICES)
    l0 = test_linda_share_group_and_reaction(lib, flags=0)
    assert l1 == l0, "LINDA flags=0 vs flags=1 mismatch"
    assert test_linda_share_group_and_reaction(lib, monstermos=False)[:2] == l1[:2]
    assert test_linda_share_group_and_reaction(lib, flags=TICK_FLAG_VALIDATE_INDICES | TICK_FLAG_LINDA_ACTIVATIONS) == l1

    e1 = test_equalize_zone(lib, n=12, flags=TICK_FLAG_VALIDATE_INDICES)
    e0 = test_equalize_zone(lib, n=12, flags=0)
    assert e1 == e0, "Monstermos flags=0 vs flags=1 mismatch"

    # Also test small zone (slow-pass only)
    test_equalize_zone(lib, n=4, flags=TICK_FLAG_VALIDATE_INDICES)
    for n in (4, 12, 200):
        for barrier in ("bit", "slot"):
            assert test_equalize_zone(lib, n, barrier=barrier) == test_equalize_zone(lib, n, 0, barrier)

    test_concurrency(lib, enter_rt=False)
    test_concurrency(lib, enter_rt=True)
    print("atmos_stress.py: ALL OK (ABI 1, layouts verified, flags=0/1 parity, 8x50 concurrency enter=False/True)")


if __name__ == "__main__":
    main()
