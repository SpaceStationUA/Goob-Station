#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later
"""Check Blood solver output and time identical, freshly restored islands."""

import ctypes as c
import statistics
import sys
import time

import physics_stress as scene


def compare(libs, world, label):
    worlds = [scene.NativeWorld(world) for _ in libs]
    for tick in range(4):
        for lib, state in zip(libs, worlds):
            assert lib.physics_core_solve_islands(c.byref(state.build_args())) == scene.STATUS_OK
        before, after = (state.snapshot_bytes() for state in worlds)
        assert before == after, (label, tick, [k for k in before if before[k] != after[k]])


def measure(libs, world, label):
    compare(libs, world, label)
    states = [scene.NativeWorld(world) for _ in range(64)]
    args = [c.byref(s.build_args()) for s in states]
    original = states[0].snapshot_bytes()
    restore = [(c.addressof(buf), original[name]) for s in states for name, buf in s.bufs.items()]
    timings = [[], []]
    for i in (0, 1, 1, 0) * 6:
        fn = libs[i].physics_core_solve_islands
        for dest, data in restore:
            c.memmove(dest, data, len(data))
        start = time.process_time_ns()
        for arg in args:
            rc = fn(arg)
        timings[i].append((time.process_time_ns() - start) / (1000 * len(args)))
        assert rc == scene.STATUS_OK
    before, after = map(statistics.median, timings)
    print(f"Blood solver {label}: median CPU us/call {before:.2f} -> {after:.2f} "
          f"({100 * (after / before - 1):+.1f}%)")


def main():
    libs = [scene.load_lib(path) for path in sys.argv[1:]]
    for seed in range(32):
        for kind, points in ((1, 1), (2, 1), (2, 2), (3, 1), (3, 2)):
            if kind == scene.MANIFOLD_CIRCLES:
                world = scene.make_circle_contact_world(seed=seed, warm=seed % 2)
            else:
                world = scene.make_face_world(kind, points, seed=seed, warm=seed % 2)
            world["cfg"]["velocity_iterations"] = (1, 4, 8, 16)[seed // 2 % 4]
            compare(libs, world, (seed, kind, points))
    print("160 solver scenes matched byte for byte over four steps each")
    measure(libs, scene.make_multi_island_world(75, 5, 2, 62), "75 islands, 124 contacts")
    for length in (2, 8):
        world = scene.make_multi_island_world(64, length, length - 1)
        for i, a in enumerate(world["c_index_a"]):
            world["c_index_b"][i] = a - 1
            world["c_inv_mass_b"][i] = world["body_inv_mass"][a - 1]
            world["c_inv_i_b"][i] = world["body_inv_i"][a - 1]
        world["body_lin_vel_x"] = [0.0] * (64 * length)
        world["body_lin_vel_y"] = [0.0] * (64 * length)
        world["body_ang_vel"] = [0.0] * (64 * length)
        measure(libs, world, f"64 chains of {length}, resting")
        world["body_lin_vel_x"][length - 1::length] = [-1.0] * 64
        measure(libs, world, f"64 chains of {length}, impact")


if __name__ == "__main__":
    main()
