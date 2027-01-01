#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later
"""Replay sampled round LINDA batches with identical buffers on four Blood builds."""
import ctypes as c
import statistics
import struct
import sys
import time

from atmos_stress import RawLindaArgs, TILE_HAS_AIR, TICK_FLAG_VALIDATE_INDICES

NAMES = ("baseline", "equal", "defer", "both")
# Each library occupies each position once and follows every other library once.
ORDER = (0, 1, 3, 2, 1, 2, 0, 3, 2, 3, 1, 0, 3, 0, 2, 1)


def sizes(fields):
    n, active, initial, groups, rules = fields[:5]
    assert 0 < active <= 31 and active <= n <= 5 * active and initial <= groups
    return (64*n, 64*n, 4*n, 4*n, 4*n, n, n, 16*n, 4*n, 4*n, 4*n, 4*n,
            4*groups, 4*groups, groups, 4*n, n, 64, 16*rules, 64*rules, 4*n, 16, 4*active)


def read_inputs(path):
    with open(path, "rb") as data:
        while header := data.read(32):
            fields = struct.unpack("<5Ii4BI", header)
            arrays = []
            for expected in sizes(fields):
                size, = struct.unpack("<I", data.read(4))
                assert size == expected
                content = data.read(size)
                assert len(content) == size
                arrays.append(content)
            yield fields, arrays


def edge_cases():
    # Isolate the last gas slot around 0.5, with a stricter, energy-limited rule first.
    for n in (1, 6):
        for rules in ([], [(13, .5)], [(3, 2), (13, .5)], [(3, 2), (0, 1)],
                      [(3, 2), (13, 0)], [(3, 2), (13, float("nan"))]):
            fields = (n, n, 0, 0, len(rules), 7, 0, 0, 0, 0, TICK_FLAG_VALIDATE_INDICES)
            arrays = [bytearray(size) for size in sizes(fields)]
            for i, amount in enumerate((.5, 0, .49999997, .50000006, float("nan"), -1)[:n]):
                struct.pack_into("<f", arrays[0], 64*i, 21)
                struct.pack_into("<f", arrays[0], 64*i + 4*13, amount)
                struct.pack_into("<f", arrays[2], 4*i, 300)
                arrays[5][i] = TILE_HAS_AIR
                struct.pack_into("<I", arrays[22], 4*i, i)
            struct.pack_into("<f", arrays[17], 0, 20)
            for r, (gas, minimum) in enumerate(rules):
                struct.pack_into("<3fI", arrays[18], 16*r, 300, 300, 1e6 if r == 0 else 0, 0)
                struct.pack_into("<f", arrays[19], 64*r + 4*gas, minimum)
            yield fields, arrays


def malformed(libs, samples):
    fields, arrays = next((f,a) for f,a in samples if f[0] > f[1] and f[-1]&1)
    n = fields[0]
    for direction in range(4):
        for invalid in (n, 0xfffffffe):
            for lib in libs:
                buffers = [c.create_string_buffer(row) for row in arrays]
                row = c.addressof(buffers[7])
                for i in range(4):
                    c.c_uint32.from_address(row+16*(n-1)+4*i).value = 0xffffffff if i != direction else invalid
                before = [b.raw for b in buffers]
                args = RawLindaArgs(*(c.addressof(b) for b in buffers), *fields)
                assert lib.atmos_core_linda_step(c.byref(args)) == -1 and lib.read_trap() == 0
                assert before == [b.raw for b in buffers]
    print('All malformed neighbor slots rejected without mutation')


def exchange_cases():
    for ta,tb in ((300,300),(310,280)):
        for mask in range(4):
            for x,y in ((0.0,-0.0),(0.001,0.001),(.0000000999,0),(.0000001001,0),
                        (float('nan'),1),(float('inf'),float('inf')),(float('inf'),0)):
                f = (2,1,0,0,0,7,1,0,0,0,TICK_FLAG_VALIDATE_INDICES)
                a = [bytearray(size) for size in sizes(f)]
                for i,r in enumerate((x,y)):
                    struct.pack_into('<f',a[0],64*i,21-i*5)
                    struct.pack_into('<f',a[0],64*i+52,r)
                    struct.pack_into('<f',a[2],4*i,(ta,tb)[i])
                    a[5][i] = TILE_HAS_AIR | ((mask >> i & 1)<<1)
                a[6][0]=1
                struct.pack_into('<8I',a[7],0,1,*([0xffffffff]*7))
                struct.pack_into('<16f',a[17],0,*([20]*16))
                yield f, a


def temperature_cases():
    # Place the gas sum and temperature gap within a few float32 ULPs of both thresholds.
    threshold = (101.325 * 2500 / (293.15 * 8.314462618)) * .001
    nearest = struct.unpack('<I',struct.pack('<f',threshold))[0]
    for temp2 in (300, 303.99997, 304, 304.00003, 296, 295.99997, float('nan')):
        for offset in range(-6, 7):
            x = struct.unpack('<f',struct.pack('<I',nearest+offset))[0]
            for levels in ([x]+[0]*13, [x]+[2**-29]*13, [2**-29]*13+[x], [x/14]*14, [x]+[0]*12+[float('nan')]):
                for monster in (0,1):
                    f = (2,1,0,0,0,7,monster,0,0,0,TICK_FLAG_VALIDATE_INDICES|2)
                    a = [bytearray(size) for size in sizes(f)]
                    for i,temp in enumerate((300,temp2)):
                        struct.pack_into('<14f',a[0],64*i,*levels)
                        struct.pack_into('<f',a[2],4*i,temp)
                        struct.pack_into('<f',a[4],4*i,2500)
                        a[5][i] = TILE_HAS_AIR
                    a[6][0] = 1
                    struct.pack_into('<8I',a[7],0,1,*([0xffffffff]*7))
                    struct.pack_into('<16f',a[17],0,*([20]*16))
                    yield f,a


def compare(libs, samples, batch, repeats=8):
    timings = [[] for _ in libs]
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
        initial = bytes(saved)
        image = c.create_string_buffer(initial, len(initial))
        base = c.addressof(image)
        args = [RawLindaArgs(*(base+p for p in off), *fields) for (fields, _), off in zip(inputs, offsets)]
        refs = [c.byref(a) for a in args]
        output = None
        times = [[] for _ in libs]
        for j, i in enumerate((0, 1, 2, 3) + ORDER * repeats):
            fn = libs[i].atmos_core_linda_step
            c.memmove(base, initial, len(initial))
            if j < len(libs):
                # Warm and verify every individual call, including the Blood runtime trap state.
                for k, ref in enumerate(refs):
                    rc = fn(ref)
                    assert rc == 0 and libs[i].read_trap() == 0, (start+k, NAMES[i], rc)
            else:
                rc = 0
                t0 = time.process_time_ns()
                for ref in refs:
                    rc |= fn(ref)
                times[i].append(time.process_time_ns() - t0)
                assert rc == 0 and libs[i].read_trap() == 0, (start, NAMES[i], rc)
            if output is None:
                output = image.raw
            if image.raw != output:
                pos = next(k for k, (a, b) in enumerate(zip(image.raw, output)) if a != b)
                row = max(k for k, off in enumerate(offsets) if off[0] <= pos)
                col = max(k for k, off in enumerate(offsets[row]) if off <= pos)
                raise AssertionError((start+row, NAMES[i], RawLindaArgs._fields_[col][0], pos-offsets[row][col]))
        if repeats:
            for i in range(len(libs)):
                timings[i].append(statistics.median(times[i]))
    if repeats:
        values = [sum(v) / len(samples) / 1000 for v in timings]
        print(f"Distribution window={batch}", *(f"{name} median={statistics.median(x/y-1 for x,y in zip(v,timings[0]))*100:+.2f}% wins={sum(x<y for x,y in zip(v,timings[0]))}/{len(v)}" for name,v in zip(NAMES[1:],timings[1:])))
        print(f"Station replay window={batch} batches={len(samples)} matched byte for byte, CPU us/call "
              f"baseline={values[0]:.3f}", *(f"{name}={v:.3f} ({100*(v/values[0]-1):+.2f}%)"
                                            for name, v in zip(NAMES[1:], values[1:])))


if __name__ == "__main__":
    libraries = [c.CDLL(p) for p in sys.argv[2:]]
    assert len(libraries) == len(NAMES) and c.sizeof(RawLindaArgs) == 216
    for lib in libraries:
        assert lib.atmos_core_abi_version() == 1
        lib.read_trap = getattr(lib, "atmos_core_last_trap_code", None) or lib.blood_last_trap_code
        lib.atmos_core_linda_step.argtypes = [c.POINTER(RawLindaArgs)]
        lib.atmos_core_linda_step.restype = c.c_int
    assert len({c.cast(lib.atmos_core_linda_step, c.c_void_p).value for lib in libraries}) == len(NAMES)
    samples = list(read_inputs(sys.argv[1]))
    assert len(samples) >= 50
    print("round LINDA samples", len(samples), "active", sum(f[1] for f, _ in samples),
          "rules", sorted({f[4] for f, _ in samples}), "tile count", sum(f[0] for f, _ in samples),
          "Monstermos on", sum(bool(f[6]) for f, _ in samples))
    malformed(libraries, samples)
    temperature = list(temperature_cases())
    compare(libraries, temperature, 32, repeats=0)
    print("LINDA temperature and sequential gas sum edge cases matched byte for byte",len(temperature))
    compare(libraries, list(exchange_cases()), 32, repeats=0)
    compare(libraries, list(edge_cases()), 32, repeats=0)
    compare(libraries, [(f[:6] + (int(not f[6]),) + f[7:], a) for f, a in samples], 32, repeats=0)
    print("LINDA edge cases and flipped Monstermos settings matched byte for byte")
    for batch in (4, 16, 32, 128):
        compare(libraries, samples, batch)
