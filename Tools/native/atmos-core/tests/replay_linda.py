#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later
"""Replay consecutive real batches from the quick Delta atmosphere benchmark."""
import ctypes as c
import statistics
import struct
import sys
import time

from atmos_stress import RawLindaArgs


def read_inputs(path):
    with open(path, "rb") as data:
        while header := data.read(32):
            fields = struct.unpack("<5Ii4BI", header)
            n, active, initial, groups, rules = fields[:5]
            assert 0 < active <= 31 and active <= n <= 5 * active and initial <= groups
            array_sizes = (64*n, 64*n, 4*n, 4*n, 4*n, n, n, 16*n, 4*n, 4*n, 4*n, 4*n,
                           4*groups, 4*groups, groups, 4*n, n, 64, 16*rules, 64*rules, 4*n, 16, 4*active)
            arrays = []
            for expected in array_sizes:
                size, = struct.unpack("<I", data.read(4))
                assert size == expected
                content = data.read(size)
                assert len(content) == size
                arrays.append(content)
            yield fields, arrays


def compare(libs, samples, batch):
    timings = [[], []]
    calls = 0
    for start in range(0, len(samples), batch):
        inputs = samples[start:start + batch]
        saved = bytearray()
        offsets = []
        for fields, arrays in inputs:
            offsets.append([])
            for blob in arrays:
                offsets[-1].append(len(saved))
                saved.extend(blob)
                saved.extend(b'\xa5' * (16 - len(blob) % 16))
        image = c.create_string_buffer(bytes(saved), len(saved))
        base = c.addressof(image)
        initial = bytes(saved)
        args = [RawLindaArgs(*(base+p for p in off), *fields) for (fields, _), off in zip(inputs, offsets)]
        refs = [c.byref(a) for a in args]
        output = None
        times = [[], []]
        for i in (0, 1, 1, 0, 1, 0, 0, 1) * 6:
            fn = libs[i].atmos_core_linda_step
            c.memmove(base, initial, len(initial))
            t0 = time.process_time_ns()
            rc = 0
            for ref in refs:
                rc |= fn(ref)
            elapsed = time.process_time_ns() - t0
            assert rc == 0
            if output is None:
                output = image.raw
            assert image.raw == output, (start, i)
            times[i].append(elapsed)
        for i in range(2):
            timings[i].append(statistics.median(times[i]))
        calls += len(refs)
    before, after = (sum(v) / calls / 1000 for v in timings)
    print(f"Delta replay window={batch} batches={calls} matched byte for byte, CPU us/call "
          f"{before:.3f} -> {after:.3f} ({100 * (after / before - 1):+.2f}%)")


if __name__ == "__main__":
    libraries = [c.CDLL(p) for p in sys.argv[2:]]
    assert len(libraries) == 2
    for lib in libraries:
        lib.atmos_core_linda_step.argtypes = [c.POINTER(RawLindaArgs)]
        lib.atmos_core_linda_step.restype = c.c_int
    samples = list(read_inputs(sys.argv[1]))
    assert len(samples) >= 50
    print("Delta LINDA samples", len(samples), "active", sum(f[1] for f, _ in samples),
          "rules", sorted({f[4] for f, _ in samples}), "tile count", sum(f[0] for f, _ in samples))
    for batch in (4, 32, 128):
        compare(libraries, samples, batch)
