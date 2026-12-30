#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later
"""Compare the Blood LINDA reaction prefilter on isolated active tiles."""

import ctypes as c
import statistics
import sys
import time

import atmos_stress as scene


def measure(libs, temperature, plasma, threshold):
    n = 4096
    stride = scene.GAS_STRIDE
    moles = (c.c_float * (n * stride))()
    for i in range(n):
        moles[i * stride] = 22
        moles[i * stride + 1] = 82
        moles[i * stride + 3] = plasma
    archive = (c.c_float * len(moles))()
    temp = (c.c_float * n)(*[temperature] * n)
    archived_temp = (c.c_float * n)()
    vol = (c.c_float * n)(*[2500] * n)
    flags = (c.c_uint8 * n)()
    bits = (c.c_uint8 * n)()
    adj = (c.c_uint32 * (n * 4))(*[scene.INVALID_SLOT] * (n * 4))
    cur, archived = (c.c_int32 * n)(), (c.c_int32 * n)()
    last, pressure = (c.c_float * n)(), (c.c_float * n)()
    direction = (c.c_uint8 * n)()
    heats = scene.default_heats()
    # Synthetic reaction requirements spanning hot, room-temperature and cold mixtures.
    rules = [(373, 1e9, 3), (373, 1e9, 4), (23, 1e9, 8), (0, 73, 4), (323, 1e9, 6),
             (850, 1e9, 7), (0, 313, 3), (200, 1e9, 7), (22, 300, 9), (1500, 1e9, 4),
             (0, 1e9, 11), (50, 273, 2)]
    headers = (scene.RawReactionHeader * len(rules))()
    reqs = (c.c_float * (stride * len(rules)))()
    for i, (low, high, gas) in enumerate(rules):
        headers[i] = scene.RawReactionHeader(low, high, threshold, 0)
        reqs[i * stride + gas] = 0.01
    output, counts = (c.c_uint32 * n)(), (c.c_uint32 * 4)()
    active = (c.c_uint32 * n)(*range(n))
    args = scene.RawLindaArgs(
        c.addressof(moles), c.addressof(archive), c.addressof(temp), c.addressof(archived_temp),
        c.addressof(vol), c.addressof(flags), c.addressof(bits), c.addressof(adj),
        c.addressof(cur), c.addressof(archived), c.addressof(last), 0, 0, 0, 0,
        c.addressof(pressure), c.addressof(direction), c.addressof(heats), c.addressof(headers),
        c.addressof(reqs), c.addressof(output), c.addressof(counts), c.addressof(active),
        n, n, 0, 0, len(rules), 5, 1, 0, 0, 0, 0,
    )
    timings = [[], []]
    snapshots = []
    ref = c.byref(args)
    for i in (0, 1, 1, 0) * 6:
        fn = libs[i].atmos_core_linda_step
        c.memset(flags, scene.TILE_HAS_AIR, n)
        c.memset(output, 0xff, c.sizeof(output))
        assert fn(ref) == 0
        snapshots.append((bytes(flags), bytes(output), bytes(counts)))
        start = time.process_time_ns()
        for _ in range(60):
            rc = fn(ref)
        timings[i].append((time.process_time_ns() - start) / 60000)
        assert rc == 0
    assert len(set(snapshots)) == 1
    before, after = map(statistics.median, timings)
    print(f"Blood LINDA {temperature} K, plasma={plasma}, threshold={threshold}, "
          f"{counts[1]}/{n} eligible: median CPU us/call {before:.2f} -> {after:.2f} "
          f"({100 * (after / before - 1):+.1f}%)")


if __name__ == "__main__":
    libraries = [c.CDLL(path) for path in sys.argv[1:]]
    for case in ((293, 0, 0), (500, 10, 0), (500, 10, 1e6), (293, 0, 1e6)):
        measure(libraries, *case)
