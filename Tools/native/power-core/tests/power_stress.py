#!/usr/bin/env python3
"""ABI layout, numeric parity, validation, and concurrency tests for libpower_core."""
import ctypes
import math
import sys
import threading

TICK_FLAG_VALIDATE_INDICES = 1

LOAD_ENABLED = 1
LOAD_PAUSED = 2
LOAD_ALIVE = 4

SUPPLY_ENABLED = 1
SUPPLY_PAUSED = 2
SUPPLY_ALIVE = 4

BAT_ENABLED = 1
BAT_PAUSED = 2
BAT_CAN_DISCHARGE = 4
BAT_CAN_CHARGE = 8
BAT_ALIVE = 16
BAT_SUP_MARKED = 32
BAT_LOAD_MARKED = 64


class RawActiveNet(ctypes.Structure):
    _fields_ = [
        ("net_slot", ctypes.c_uint32),
        ("load_start", ctypes.c_uint32),
        ("load_len", ctypes.c_uint32),
        ("bat_load_start", ctypes.c_uint32),
        ("bat_load_len", ctypes.c_uint32),
        ("sup_start", ctypes.c_uint32),
        ("sup_len", ctypes.c_uint32),
        ("bat_sup_start", ctypes.c_uint32),
        ("bat_sup_len", ctypes.c_uint32),
    ]


class RawSupply(ctypes.Structure):
    _fields_ = [
        ("max_supply", ctypes.c_float),
        ("ramp_rate", ctypes.c_float),
        ("ramp_tolerance", ctypes.c_float),
        ("ramp_scaling", ctypes.c_float),
        ("current_supply", ctypes.c_float),
        ("ramp_target", ctypes.c_float),
        ("ramp_position", ctypes.c_float),
        ("available_supply", ctypes.c_float),
        ("flags", ctypes.c_uint8),
        ("_pad0", ctypes.c_uint8),
        ("_pad1", ctypes.c_uint8),
        ("_pad2", ctypes.c_uint8),
    ]


class RawBattery(ctypes.Structure):
    _fields_ = [
        ("capacity", ctypes.c_float),
        ("max_charge_rate", ctypes.c_float),
        ("max_supply", ctypes.c_float),
        ("ramp_tolerance", ctypes.c_float),
        ("ramp_rate", ctypes.c_float),
        ("efficiency", ctypes.c_float),
        ("ramp_position", ctypes.c_float),
        ("current_supply", ctypes.c_float),
        ("current_storage", ctypes.c_float),
        ("current_receiving", ctypes.c_float),
        ("loading_network_demand", ctypes.c_float),
        ("available_supply", ctypes.c_float),
        ("desired_power", ctypes.c_float),
        ("ramp_target", ctypes.c_float),
        ("max_effective_supply", ctypes.c_float),
        ("flags", ctypes.c_uint8),
        ("_pad0", ctypes.c_uint8),
        ("_pad1", ctypes.c_uint8),
        ("_pad2", ctypes.c_uint8),
    ]


class RawNetworkStats(ctypes.Structure):
    _fields_ = [
        ("last_combined_load", ctypes.c_float),
        ("last_combined_supply", ctypes.c_float),
        ("last_combined_max_supply", ctypes.c_float),
    ]


class RawPowerTickArgs(ctypes.Structure):
    _fields_ = [
        ("load_desired_ptr", ctypes.c_uint64),
        ("load_receiving_ptr", ctypes.c_uint64),
        ("load_flags_ptr", ctypes.c_uint64),
        ("load_prev_recv_ptr", ctypes.c_uint64),
        ("alive_loads_ptr", ctypes.c_uint64),
        ("supplies_ptr", ctypes.c_uint64),
        ("alive_supplies_ptr", ctypes.c_uint64),
        ("batteries_ptr", ctypes.c_uint64),
        ("bat_prev_supply_ptr", ctypes.c_uint64),
        ("alive_batteries_ptr", ctypes.c_uint64),
        ("net_stats_ptr", ctypes.c_uint64),
        ("active_nets_ptr", ctypes.c_uint64),
        ("csr_loads_ptr", ctypes.c_uint64),
        ("csr_bat_loads_ptr", ctypes.c_uint64),
        ("csr_supplies_ptr", ctypes.c_uint64),
        ("csr_bat_supplies_ptr", ctypes.c_uint64),
        ("out_changed_loads_ptr", ctypes.c_uint64),
        ("out_changed_bat_supply_ptr", ctypes.c_uint64),
        ("out_counts_ptr", ctypes.c_uint64),
        ("load_cap", ctypes.c_uint32),
        ("alive_loads_count", ctypes.c_uint32),
        ("supply_cap", ctypes.c_uint32),
        ("alive_supplies_count", ctypes.c_uint32),
        ("battery_cap", ctypes.c_uint32),
        ("alive_batteries_count", ctypes.c_uint32),
        ("net_cap", ctypes.c_uint32),
        ("active_nets_count", ctypes.c_uint32),
        ("csr_loads_len", ctypes.c_uint32),
        ("csr_bat_loads_len", ctypes.c_uint32),
        ("csr_supplies_len", ctypes.c_uint32),
        ("csr_bat_supplies_len", ctypes.c_uint32),
        ("frame_time", ctypes.c_float),
        ("flags", ctypes.c_uint32),
    ]


def addr(arr):
    return ctypes.addressof(arr) if arr is not None else 0


def close(a, b, tol=1e-4):
    assert abs(a - b) <= tol, f"expected {b}, got {a} (diff={abs(a - b)})"


class SimBuf:
    def __init__(self, loads, sups, bats, nets, csr_l, csr_bl, csr_s, csr_bs, alive_l=None, alive_s=None, alive_b=None):
        n_l = max(1, len(loads))
        n_s = max(1, len(sups))
        n_b = max(1, len(bats))
        n_n = max(1, len(nets))
        self.load_desired = (ctypes.c_float * n_l)(*loads)
        self.load_receiving = (ctypes.c_float * n_l)()
        self.load_flags = (ctypes.c_uint8 * n_l)(*([LOAD_ENABLED | LOAD_ALIVE] * len(loads)))
        self.load_prev = (ctypes.c_float * n_l)()
        self.alive_loads = (ctypes.c_uint32 * n_l)(*(alive_l if alive_l is not None else range(len(loads))))
        self.n_alive_loads = len(alive_l) if alive_l is not None else len(loads)

        self.supplies = (RawSupply * n_s)(*sups)
        self.alive_sups = (ctypes.c_uint32 * n_s)(*(alive_s if alive_s is not None else range(len(sups))))
        self.n_alive_sups = len(alive_s) if alive_s is not None else len(sups)

        self.batteries = (RawBattery * n_b)(*bats)
        self.bat_prev = (ctypes.c_float * n_b)()
        self.alive_bats = (ctypes.c_uint32 * n_b)(*(alive_b if alive_b is not None else range(len(bats))))
        self.n_alive_bats = len(alive_b) if alive_b is not None else len(bats)

        self.net_stats = (RawNetworkStats * n_n)()
        self.active_nets = (RawActiveNet * max(1, len(nets)))(*nets)
        self.n_nets = len(nets)

        self.csr_l = (ctypes.c_uint32 * max(1, len(csr_l)))(*csr_l)
        self.csr_bl = (ctypes.c_uint32 * max(1, len(csr_bl)))(*csr_bl)
        self.csr_s = (ctypes.c_uint32 * max(1, len(csr_s)))(*csr_s)
        self.csr_bs = (ctypes.c_uint32 * max(1, len(csr_bs)))(*csr_bs)
        self.len_csr_l = len(csr_l)
        self.len_csr_bl = len(csr_bl)
        self.len_csr_s = len(csr_s)
        self.len_csr_bs = len(csr_bs)

        self.out_loads = (ctypes.c_uint32 * n_l)()
        self.out_bats = (ctypes.c_uint32 * n_b)()
        self.out_counts = (ctypes.c_uint32 * 2)()

    def args(self, dt=0.05, flags=TICK_FLAG_VALIDATE_INDICES):
        return RawPowerTickArgs(
            load_desired_ptr=addr(self.load_desired),
            load_receiving_ptr=addr(self.load_receiving),
            load_flags_ptr=addr(self.load_flags),
            load_prev_recv_ptr=addr(self.load_prev),
            alive_loads_ptr=addr(self.alive_loads),
            supplies_ptr=addr(self.supplies),
            alive_supplies_ptr=addr(self.alive_sups),
            batteries_ptr=addr(self.batteries),
            bat_prev_supply_ptr=addr(self.bat_prev),
            alive_batteries_ptr=addr(self.alive_bats),
            net_stats_ptr=addr(self.net_stats),
            active_nets_ptr=addr(self.active_nets),
            csr_loads_ptr=addr(self.csr_l),
            csr_bat_loads_ptr=addr(self.csr_bl),
            csr_supplies_ptr=addr(self.csr_s),
            csr_bat_supplies_ptr=addr(self.csr_bs),
            out_changed_loads_ptr=addr(self.out_loads),
            out_changed_bat_supply_ptr=addr(self.out_bats),
            out_counts_ptr=addr(self.out_counts),
            load_cap=len(self.load_desired),
            alive_loads_count=self.n_alive_loads,
            supply_cap=len(self.supplies),
            alive_supplies_count=self.n_alive_sups,
            battery_cap=len(self.batteries),
            alive_batteries_count=self.n_alive_bats,
            net_cap=len(self.net_stats),
            active_nets_count=self.n_nets,
            csr_loads_len=self.len_csr_l,
            csr_bat_loads_len=self.len_csr_bl,
            csr_supplies_len=self.len_csr_s,
            csr_bat_supplies_len=self.len_csr_bs,
            frame_time=dt,
            flags=flags,
        )


def make_supply(max_sup, rate=5000.0, tol=5000.0, scaling=1.2, pos=0.0, flags=SUPPLY_ENABLED | SUPPLY_ALIVE):
    return RawSupply(
        max_supply=max_sup, ramp_rate=rate, ramp_tolerance=tol, ramp_scaling=scaling,
        current_supply=0.0, ramp_target=0.0, ramp_position=pos, available_supply=0.0,
        flags=flags, _pad0=0, _pad1=0, _pad2=0,
    )


def make_bat(cap=10000.0, max_chg=500.0, max_sup=1000.0, tol=500.0, rate=100.0, eff=1.0, storage=5000.0, pos=0.0,
             flags=BAT_ENABLED | BAT_CAN_CHARGE | BAT_CAN_DISCHARGE | BAT_ALIVE):
    return RawBattery(
        capacity=cap, max_charge_rate=max_chg, max_supply=max_sup, ramp_tolerance=tol, ramp_rate=rate,
        efficiency=eff, ramp_position=pos, current_supply=0.0, current_storage=storage, current_receiving=0.0,
        loading_network_demand=0.0, available_supply=0.0, desired_power=0.0, ramp_target=0.0,
        max_effective_supply=0.0, flags=flags, _pad0=0, _pad1=0, _pad2=0,
    )


def test_surplus_and_dirty(lib):
    sim = SimBuf(
        loads=[200.0, 300.0],
        sups=[make_supply(1000.0, rate=1000.0, tol=500.0, scaling=1.2, pos=100.0)],
        bats=[],
        nets=[RawActiveNet(0, 0, 2, 0, 0, 0, 1, 0, 0)],
        csr_l=[0, 1], csr_bl=[], csr_s=[0], csr_bs=[],
    )
    a = sim.args(0.05)
    assert lib.power_core_tick(ctypes.byref(a)) == 0
    close(sim.load_receiving[0], 200.0)
    close(sim.load_receiving[1], 300.0)
    close(sim.supplies[0].current_supply, 500.0)
    expected_pos = 100.0 * math.pow(1.2, 0.05) + 1000.0 * 0.05
    close(sim.supplies[0].ramp_position, expected_pos)
    assert sim.out_counts[0] == 2
    assert list(sim.out_loads[:2]) == [0, 1]
    assert sim.out_counts[1] == 0

    # Second steady tick: dirty lists must be empty.
    assert lib.power_core_tick(ctypes.byref(a)) == 0
    assert sim.out_counts[0] == 0
    assert sim.out_counts[1] == 0


def test_brownout_and_disabled_paused(lib):
    sim = SimBuf(
        loads=[400.0, 600.0, 500.0, 500.0],
        sups=[make_supply(500.0, tol=500.0)],
        bats=[],
        nets=[RawActiveNet(0, 0, 4, 0, 0, 0, 1, 0, 0)],
        csr_l=[0, 1, 2, 3], csr_bl=[], csr_s=[0], csr_bs=[],
    )
    sim.load_flags[2] = LOAD_ALIVE  # disabled
    sim.load_flags[3] = LOAD_ENABLED | LOAD_PAUSED | LOAD_ALIVE  # paused
    sim.load_receiving[3] = 77.0
    a = sim.args(0.05)
    assert lib.power_core_tick(ctypes.byref(a)) == 0
    close(sim.load_receiving[0], 200.0)
    close(sim.load_receiving[1], 300.0)
    close(sim.load_receiving[2], 0.0)
    close(sim.load_receiving[3], 77.0)  # paused untouched
    assert sim.out_counts[0] == 2


def test_two_layer_battery_hierarchy_and_self_loop(lib):
    # Layer 0 (net 0): load=400, battery 0 discharges.
    # Layer 1 (net 1): supply=1000, battery 0 charges.
    # Layer 2 (net 2): battery 1 self-looped with load=100.
    sim = SimBuf(
        loads=[400.0, 100.0],
        sups=[make_supply(1000.0, tol=1000.0)],
        bats=[
            make_bat(cap=10000.0, max_chg=500.0, max_sup=1000.0, tol=1000.0, eff=0.5, storage=5000.0),
            make_bat(cap=10000.0, max_chg=500.0, max_sup=500.0, tol=500.0, eff=1.0, storage=1000.0),
        ],
        nets=[
            RawActiveNet(0, 0, 1, 0, 0, 0, 0, 0, 1),
            RawActiveNet(1, 0, 0, 0, 1, 0, 1, 0, 0),
            RawActiveNet(2, 1, 1, 1, 1, 0, 0, 1, 1),
        ],
        csr_l=[0, 1], csr_bl=[0, 1], csr_s=[0], csr_bs=[0, 1],
    )
    a = sim.args(0.05)
    assert lib.power_core_tick(ctypes.byref(a)) == 0
    close(sim.load_receiving[0], 400.0)
    close(sim.batteries[0].current_supply, 400.0)
    assert sim.batteries[0].current_receiving > 0.0
    assert (sim.batteries[0].flags & (BAT_SUP_MARKED | BAT_LOAD_MARKED)) == 0
    assert sim.out_counts[1] == 2  # both batteries transitioned 0 -> >0


def test_validation_zero_mutation(lib):
    assert lib.power_core_tick(0) == -1

    sim = SimBuf(
        loads=[200.0],
        sups=[make_supply(1000.0)],
        bats=[],
        nets=[RawActiveNet(0, 0, 1, 0, 0, 0, 1, 0, 0)],
        csr_l=[0], csr_bl=[], csr_s=[0], csr_bs=[],
    )
    sim.load_receiving[0] = 123.0

    for bad_dt in (0.0, -0.05, float("nan"), float("inf")):
        a = sim.args(bad_dt)
        assert lib.power_core_tick(ctypes.byref(a)) == -1
        assert sim.load_receiving[0] == 123.0

    a = sim.args(0.05)
    a.csr_loads_ptr = addr((ctypes.c_uint32 * 1)(99))
    assert lib.power_core_tick(ctypes.byref(a)) == -1
    assert sim.load_receiving[0] == 123.0

    a = sim.args(0.05)
    a.active_nets_ptr = addr((RawActiveNet * 1)(RawActiveNet(0, 0, 2, 0, 0, 0, 1, 0, 0)))
    assert lib.power_core_tick(ctypes.byref(a)) == -1
    assert sim.load_receiving[0] == 123.0


def test_validate_flag_parity(lib):
    sim_checked = SimBuf(
        loads=[200.0, 350.0],
        sups=[make_supply(1000.0, rate=250.0, tol=400.0, scaling=1.15, pos=80.0)],
        bats=[make_bat(storage=2000.0, tol=500.0)],
        nets=[RawActiveNet(0, 0, 2, 0, 1, 0, 1, 0, 1)],
        csr_l=[0, 1], csr_bl=[0], csr_s=[0], csr_bs=[0],
    )
    sim_fast = SimBuf(
        loads=[200.0, 350.0],
        sups=[make_supply(1000.0, rate=250.0, tol=400.0, scaling=1.15, pos=80.0)],
        bats=[make_bat(storage=2000.0, tol=500.0)],
        nets=[RawActiveNet(0, 0, 2, 0, 1, 0, 1, 0, 1)],
        csr_l=[0, 1], csr_bl=[0], csr_s=[0], csr_bs=[0],
    )
    a_checked = sim_checked.args(0.05, flags=TICK_FLAG_VALIDATE_INDICES)
    a_fast = sim_fast.args(0.05, flags=0)
    for _ in range(10):
        assert lib.power_core_tick(ctypes.byref(a_checked)) == 0
        assert lib.power_core_tick(ctypes.byref(a_fast)) == 0
        assert list(sim_checked.load_receiving) == list(sim_fast.load_receiving)
        assert list(sim_checked.out_counts) == list(sim_fast.out_counts)
        assert sim_checked.supplies[0].ramp_position == sim_fast.supplies[0].ramp_position
        assert sim_checked.batteries[0].current_storage == sim_fast.batteries[0].current_storage
        assert sim_checked.net_stats[0].last_combined_load == sim_fast.net_stats[0].last_combined_load

    # Without TICK_FLAG_VALIDATE_INDICES, header checks still reject bad frame_time.
    bad = sim_fast.args(0.0, flags=0)
    assert lib.power_core_tick(ctypes.byref(bad)) == -1


def test_concurrency(lib, enter_rt):
    has_enter = hasattr(lib, "blood_thread_enter") and hasattr(lib, "blood_thread_leave")
    errors = []

    def worker(tid):
        try:
            if enter_rt and has_enter:
                lib.blood_thread_enter()
            try:
                sim = SimBuf(
                    loads=[100.0 + tid, 200.0],
                    sups=[make_supply(1000.0, rate=100.0, tol=500.0, pos=50.0)],
                    bats=[make_bat(storage=2000.0, tol=500.0)],
                    nets=[RawActiveNet(0, 0, 2, 0, 1, 0, 1, 0, 1)],
                    csr_l=[0, 1], csr_bl=[0], csr_s=[0], csr_bs=[0],
                )
                a = sim.args(0.05)
                for _ in range(50):
                    rc = lib.power_core_tick(ctypes.byref(a))
                    assert rc == 0
                    close(sim.load_receiving[0], 100.0 + tid)
                    close(sim.load_receiving[1], 200.0)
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
    if hasattr(lib, "power_core_thread_enter"):
        lib.blood_thread_enter = lib.power_core_thread_enter
        lib.blood_thread_leave = lib.power_core_thread_leave
    lib.blood_thread_enter.restype = ctypes.c_int32
    lib.blood_thread_leave.restype = None
    lib.power_core_abi_version.argtypes = []
    lib.power_core_abi_version.restype = ctypes.c_uint32
    lib.power_core_tick.argtypes = [ctypes.c_void_p]
    lib.power_core_tick.restype = ctypes.c_int32

    assert lib.power_core_abi_version() == 1
    assert ctypes.sizeof(RawActiveNet) == 36, ctypes.sizeof(RawActiveNet)
    assert ctypes.sizeof(RawSupply) == 36, ctypes.sizeof(RawSupply)
    assert ctypes.sizeof(RawBattery) == 64, ctypes.sizeof(RawBattery)
    assert ctypes.sizeof(RawNetworkStats) == 12, ctypes.sizeof(RawNetworkStats)
    assert ctypes.sizeof(RawPowerTickArgs) == 208, ctypes.sizeof(RawPowerTickArgs)

    test_surplus_and_dirty(lib)
    test_brownout_and_disabled_paused(lib)
    test_two_layer_battery_hierarchy_and_self_loop(lib)
    test_validation_zero_mutation(lib)
    test_validate_flag_parity(lib)
    test_concurrency(lib, enter_rt=False)
    test_concurrency(lib, enter_rt=True)
    print("power_stress.py: ALL OK (ABI 1, layouts verified, 8x50 concurrency enter=False/True)")


if __name__ == "__main__":
    main()
