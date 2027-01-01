#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later
"""Compare two PVS libraries on identical ABI 3 inputs. Only time native calls."""

import ctypes as c
import random
import statistics
import struct
import sys
import time

import direct_stress as scene


def planner(path):
    lib = c.CDLL(path)
    assert lib.pvs_core_abi_version() == 3
    fn = lib.pvs_core_plan_direct
    fn.restype = c.c_int64
    fn.argtypes = [c.c_void_p, c.c_uint32, c.c_void_p, c.c_void_p, c.c_uint32,
                   c.c_void_p, c.c_uint32, c.c_void_p, c.c_size_t, c.c_void_p, c.c_size_t]
    return fn


def compare(planners, label, meta, chunks, contents, history, sessions, measure=False, tick=100):
    # Prepare all buffers outside the timed loop, including an unaligned destination.
    data = [c.create_string_buffer(history) for _ in sessions]
    pointers = (c.c_void_p * len(data))(*(c.addressof(d) for d in data))
    packet = bytearray(scene.build_pack(sessions))
    struct.pack_into("<I", packet, 12, tick)
    packet = bytes(packet)
    capacity = 4 + len(data) * (8 + 16 * scene.N)
    out = c.create_string_buffer(capacity + 2)
    args = (meta, scene.N, pointers, chunks, scene.CHUNKS, contents, scene.N, packet,
            len(packet), c.byref(out, 1), capacity)

    inputs = bytes(meta), bytes(chunks), bytes(contents), packet
    def run(fn):
        c.memset(out, 0xA5, len(out))
        size = fn(*args)
        assert 0 < size <= capacity and out[0] == out[-1] == b"\xa5", (label, size)
        assert all(d.raw[:-1] == history for d in data), label
        assert (bytes(meta), bytes(chunks), bytes(contents), packet) == inputs
        return out[1:1 + size]

    expected = run(planners[0])
    assert run(planners[1]) == expected, label
    if not measure:
        for p in planners:
            c.memset(out, 0xA5, len(out))
            assert p(*args[:-1], len(expected)-1) == -2
            assert out.raw == b"\xa5" * len(out)
            assert p(*args[:-3], len(packet)-1, args[-2], capacity) == -1
            assert out.raw == b"\xa5" * len(out)
            assert p(*args[:-1], len(expected)) == len(expected)
            assert out[1:1+len(expected)] == expected and out[0] == out[len(expected)+1] == b"\xa5"
        return
    timings = [[], []]
    for p in planners:
        for _ in range(32):
            p(*args)
    for i in (0, 1, 1, 0) * 6:
        fn = planners[i]
        start = time.process_time_ns()
        for _ in range(200):
            size = fn(*args)
        timings[i].append((time.process_time_ns() - start) / 200_000)
        assert size == len(expected) and out[1:1 + size] == expected, label
    before, after = map(statistics.median, timings)
    print(f"Blood PVS {label}: {len(expected)} bytes, median CPU us/call "
          f"{before:.2f} -> {after:.2f} ({100 * (after / before - 1):+.1f}%)")


def main():
    planners = [planner(path) for path in sys.argv[1:]]
    meta = c.create_string_buffer(scene.build_meta())
    raw, ids = scene.build_chunks()
    chunks = c.create_string_buffer(raw)
    contents = (c.c_uint32 * len(ids))(*ids)
    rng = random.Random(0x505653)
    initial = scene.initial_data()
    current = struct.pack("<IIII", 99, 0, 99, 0) * scene.N
    for i in range(512):
        sessions = []
        for _ in range(1 + i % 4):
            session = scene.session_inputs(rng.randrange(6))
            session["new_limit"] = rng.randrange(200)
            session["enter_limit"] = rng.randrange(120)
            session["chunk_inputs"] = [(rng.randrange(scene.CHUNKS + 1), rng.uniform(0, 40))
                                       for _ in range(rng.randrange(90))]
            def chain():
                return [rng.choice([rng.randrange(scene.N), 9, scene.N + 1]) for j in range(rng.randrange(7))]
            def group():
                return chain(), [(rng.choice([rng.randrange(scene.N), 31, scene.N + 1]), rng.randrange(6)) for j in range(rng.randrange(22))]
            session['forced_chains']=[chain() for j in range(rng.randrange(7))]
            session['expand_flat']=[chain() for j in range(rng.randrange(11))]
            session['expand_groups']=[group() for j in range(rng.randrange(9))]
            session['session_overrides']=[group() for j in range(rng.randrange(8))]
            sessions.append(session)
        compare(planners, i, meta, chunks, contents, initial if i % 3 else current, sessions)
    for j in range(22):
        history = b"".join(struct.pack("<IIII", rng.choice([0, 98, 99, 100]), rng.choice([0, 98, 99, 100]),
                                       rng.choice([0, 97, 99, 100]), 0) for _ in range(scene.N))
        for i in range(scene.N):
            struct.pack_into("<IIHBBI", meta, 16*i, i, rng.choice([0,99,100]), rng.randrange(8), rng.randrange(8), 0, 0)
            contents[i] = rng.randrange(scene.N+70) if i%9 else 0xffffffff
        for i in range(scene.CHUNKS):
            struct.pack_into("<IIBBBBIII", chunks, 24*i, rng.randrange(5), 1, i%2, 0,0,0,
                             rng.randrange(10),rng.randrange(scene.N+100),rng.randrange(75))
        random_sessions=[scene.session_inputs(i%6) for i in range(5)]
        for ss in random_sessions:
            ss["from_tick"]=rng.choice([0, 1, 96, 99, 100])
            ss["new_limit"]=rng.choice([0, 1, 12, 50, 500])
            ss["enter_limit"]=rng.choice([0, 1, 12, 50, 500])
        compare(planners, j, meta, chunks, contents, history, random_sessions)
    for tick in (1, 2, 0x7fffffff, 0xffffffff):
        for from_tick in (0, 1, tick-1, tick):
            prior = struct.pack("<IIII", tick-1, 0, tick-1, 0) * scene.N
            family = [dict(scene.session_inputs(4), from_tick=from_tick, requested_full=full,
                           new_limit=limit, enter_limit=limit) for limit in [0, 1, 50, 10000] for full in [0,1]]
            compare(planners, (tick, from_tick), meta, chunks, contents, prior, family, tick=tick)
    print("16 first and last tick batches matched")
    print("22 randomized edge batches (first tick, last seen, ACK, invalid indices, clipped chunks) matched")
    meta = c.create_string_buffer(scene.build_meta())
    raw, ids = scene.build_chunks()
    chunks = c.create_string_buffer(raw)
    contents = (c.c_uint32 * len(ids))(*ids)
    old_count = scene.CHUNKS
    scene.CHUNKS = 0
    single = scene.session_inputs(4)
    compare(planners, "empty-batch", meta, chunks, contents, current, [single])
    scene.CHUNKS = old_count
    print("512 single and batched plans matched byte for byte")

    session = scene.session_inputs(4)
    for label, modified_every in (("static", 0), ("mixed", 100), ("dirty", 1)):
        for idx in range(scene.N):
            changed = modified_every and idx % modified_every == 0
            struct.pack_into("<I", meta, idx * 16 + 4, 100 if changed else 99)
        compare(planners, label, meta, chunks, contents, current, [session], measure=True)
    compare(planners, "enter", meta, chunks, contents, initial, [session], measure=True)

    for density in (100, 500, 2000, 8000):
        struct.pack_into("<IIBBBBIII", chunks, 0, 0, 1, 0,0,0,0, density, 0, density)
        start = dict(session, chunk_inputs=[(0,1.)], from_tick=0, requested_full=1, new_limit=50, enter_limit=200)
        compare(planners, f"fresh-{density}", meta, chunks, contents, initial,[start],measure=True)
        for k in (0, 1, 24, 25, 26, 40, 50, 51, 100, 101, density):
            small=dict(start, new_limit=k)
            small2=dict(start, enter_limit=k)
            compare(planners, f"fresh-{density}-{k}", meta, chunks, contents, initial,[small,small2])
    # Scattered indices, near the default number of slots, with a sparse mixture of changes.
    scene.N = 65536
    scene.CHUNKS = scene.N // scene.CHUNK_ENTITIES
    raw, ids = scene.build_chunks()
    chunks = c.create_string_buffer(raw)
    order = list(range(scene.N))
    rng.shuffle(order)
    contents = (c.c_uint32 * len(order))(*order)
    meta = c.create_string_buffer(scene.build_meta())
    current = struct.pack("<IIII", 99, 0, 99, 0) * scene.N
    for i in range(scene.N):
        struct.pack_into("<I", meta, i * 16 + 4, 100 if i % 50 == 0 else 99)
    for count in [0, 1, 6, 24, 40, 55, 76, 90]:
        session["chunk_inputs"] = [(idx, rng.uniform(0, 35)) for idx in rng.sample(range(scene.CHUNKS), count)]
        compare(planners, f"scatter-{count}", meta, chunks, contents, current, [session], measure=True)
    session["chunk_inputs"] = [(6, 1.)] * 75
    compare(planners, "duplicates", meta, chunks, contents, current, [session], measure=True)
    session["chunk_inputs"] = [(i, 1.) for i in range(50)]
    limited = dict(session, new_limit=50, enter_limit=200)
    for period in [20, 2, 1]:
        changed = b"".join(struct.pack("<IIII", 0,0,0,0) if i % period == 0 and i > 50 else
                            struct.pack("<IIII", 99,0,99,0) for i in range(scene.N))
        compare(planners, f"enter-{100//period}pct", meta, chunks, contents, changed, [limited], measure=True)
    delayed = struct.pack("<IIII", 99, 0, 96, 0) * scene.N
    compare(planners, "late-ack", meta, chunks, contents, delayed, [limited], measure=True)
    session["requested_full"] = 1
    compare(planners, "full-update", meta, chunks, contents, current, [session], measure=True)
    session["from_tick"] = 0
    session["enter_limit"] = 60
    compare(planners, "enter-limit", meta, chunks, contents, current, [session], measure=True)


if __name__ == "__main__":
    main()
