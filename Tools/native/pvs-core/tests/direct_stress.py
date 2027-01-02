#!/usr/bin/env python3
"""Focused ABI 3 tests for pvs_core_plan_direct.

Covers force/expand/session-override paths, budget/visibility handling, -2 rollback,
batch vs per-session packs, and concurrent calls with shared read-only metadata/chunks.
"""

import argparse
import ctypes
import os
import struct
import sys
import threading
import time

N = 8000
CHUNK_ENTITIES = 100
CHUNKS = N // CHUNK_ENTITIES
OUT_LEN = 4 * 1024 * 1024
META_BYTES = N * 16
DATA_BYTES = N * 16


def build_meta():
    meta = bytearray()
    for i in range(N):
        vis = 3 if i % 9 == 0 else 1
        meta += struct.pack("<IIHBBI", i, 0 if i % 13 == 0 else 100, vis, 0, 0, 0)
    return bytes(meta)


def build_chunks():
    chunks = bytearray()
    contents = []
    for c in range(CHUNKS):
        start = len(contents)
        for j in range(CHUNK_ENTITIES):
            contents.append(c * CHUNK_ENTITIES + j)
        chunks += struct.pack(
            "<IIBBBBIII",
            0 if c % 2 == 0 else 2,
            1,
            1 if c % 2 == 0 else 0,
            0,
            0,
            0,
            10 if c % 3 == 0 else CHUNK_ENTITIES,
            start,
            CHUNK_ENTITIES,
        )
    return bytes(chunks), contents


def initial_data():
    data = bytearray(DATA_BYTES)
    for i in range(N):
        last_seen = 99 if i % 17 == 0 else (98 if i % 11 == 0 else 0)
        last_left = 97 if i % 19 == 0 else 0
        acked = 95 if i % 23 == 0 else 0
        struct.pack_into("<IIII", data, i * 16, last_seen, last_left, acked, 0)
    return bytes(data)


def chain(buf, values):
    buf += struct.pack("<I", len(values))
    for v in values:
        buf += struct.pack("<I", v)


def group(buf, chain_values, nodes):
    chain(buf, chain_values)
    buf += struct.pack("<I", len(nodes))
    for idx, depth in nodes:
        buf += struct.pack("<II", idx, depth)


def session_inputs(index):
    return {
        "vis_mask": 3 if index % 2 == 0 else 1,
        "from_tick": 99 if index % 3 != 0 else 0,
        "requested_full": 1 if index == 2 else 0,
        "new_limit": 40 if index == 1 else 1_000_000,
        "enter_limit": 6 if index == 1 else 1_000_000,
        "forced_chains": [[15, 16], [17, 18, 19]],
        "expand_mask": 3,
        "expand_flat": [[20, 21]],
        "expand_groups": [
            ([22, 23], [(24, 0), (25, 1), (26, 1), (27, 0)]),
        ],
        "session_overrides": [
            ([28, 29], [(30, 0), (31, 1)]),
            ([32], []),
        ],
        "chunk_inputs": [(c % CHUNKS, 1.0 if c % 2 == 0 else 30.0) for c in range(0, CHUNKS, 2)],
    }


def build_pack(sessions):
    pack = bytearray(b"PVSDIR2\0")
    pack += struct.pack("<IIff", 2, 100, 32.0, 8.0)
    force = [3, 4, 5]
    global_overrides = [6, 7, 8]
    pack += struct.pack("<I", len(force))
    for v in force:
        pack += struct.pack("<I", v)
    pack += struct.pack("<I", len(global_overrides))
    for v in global_overrides:
        pack += struct.pack("<I", v)
    pack += struct.pack("<I", len(sessions))

    for s in sessions:
        pack += struct.pack("<II", s["vis_mask"], s["from_tick"])
        pack += struct.pack("<BBBB", s["requested_full"], 0, 0, 0)
        pack += struct.pack("<II", s["new_limit"], s["enter_limit"])

        pack += struct.pack("<I", len(s["forced_chains"]))
        for c in s["forced_chains"]:
            chain(pack, c)

        pack += struct.pack("<II", s["expand_mask"], len(s["expand_flat"]))
        for c in s["expand_flat"]:
            chain(pack, c)

        pack += struct.pack("<I", len(s["expand_groups"]))
        for c, nodes in s["expand_groups"]:
            group(pack, c, nodes)

        pack += struct.pack("<I", len(s["session_overrides"]))
        for c, nodes in s["session_overrides"]:
            group(pack, c, nodes)

        pack += struct.pack("<I", len(s["chunk_inputs"]))
        for chunk_id, distance in s["chunk_inputs"]:
            pack += struct.pack("<If", chunk_id, distance)
    return bytes(pack)


def call(lib, meta, chunks, contents, data_arrays, pack, out_len):
    data_ptrs = (ctypes.c_uint64 * len(data_arrays))(*[ctypes.addressof(d) for d in data_arrays])
    # The direct planner accepts byte-aligned input and output.
    pack_buf = (ctypes.c_ubyte * (len(pack) + 1)).from_buffer_copy(b"\xa5" + pack)
    out = (ctypes.c_ubyte * (out_len + 2))()
    out[0] = out[-1] = 0xA5
    written = lib.pvs_core_plan_direct(
        ctypes.addressof(meta),
        N,
        ctypes.addressof(data_ptrs),
        ctypes.addressof(chunks),
        CHUNKS,
        ctypes.addressof(contents),
        N,
        ctypes.addressof(pack_buf) + 1,
        len(pack),
        ctypes.addressof(out) + 1,
        out_len,
    )
    assert out[0] == out[-1] == 0xA5, "planner wrote outside the destination"
    assert written <= out_len
    if written <= 0:
        assert not any(out[1:-1]), "planner wrote a partial result before returning an error"
        return written, b""
    return written, bytes(out[1:written + 1])


def split_sessions(out, count):
    at = 0
    sessions = struct.unpack_from("<I", out, at)[0]
    at += 4
    assert sessions == count, (sessions, count)
    blocks = []
    for _ in range(count):
        start = at
        index_count = struct.unpack_from("<I", out, at)[0]
        at += 4 + index_count * 4
        state_count = struct.unpack_from("<I", out, at)[0]
        at += 4 + state_count * 12
        blocks.append(out[start:at])
    assert at == len(out), (at, len(out))
    return blocks


def commit_plan(out, data_arrays, cur_tick):
    """Mirror the C# commit phase: set LastSeen only after every plan succeeded."""
    at = 0
    sessions = struct.unpack_from("<I", out, at)[0]
    at += 4
    assert sessions == len(data_arrays), (sessions, len(data_arrays))
    for s in range(sessions):
        index_count = struct.unpack_from("<I", out, at)[0]
        at += 4
        indices = struct.unpack_from(f"<{index_count}I", out, at)
        at += index_count * 4
        data = data_arrays[s]
        for idx in indices:
            struct.pack_into("<I", data, idx * 16, cur_tick)
        state_count = struct.unpack_from("<I", out, at)[0]
        at += 4 + state_count * 12
    assert at == len(out), (at, len(out))


def decode_plan(out):
    at = 0
    sessions = struct.unpack_from("<I", out, at)[0]
    at += 4
    result = []
    for _ in range(sessions):
        index_count = struct.unpack_from("<I", out, at)[0]
        at += 4
        indices = list(struct.unpack_from(f"<{index_count}I", out, at))
        at += index_count * 4
        state_count = struct.unpack_from("<I", out, at)[0]
        at += 4 + state_count * 12
        result.append(indices)
    assert at == len(out), (at, len(out))
    return result


def check_direct_packet(lib, meta, chunks, contents):
    # Check exact bytes independently of the planner, including two failed chains,
    # a failed DFS child, overrides, distant LOD, duplicates and unchanged entities.
    session = dict(
        vis_mask=1, from_tick=99, requested_full=0, new_limit=0, enter_limit=0,
        forced_chains=[[10, N, 11], [13]], expand_mask=1, expand_flat=[[12, 13]],
        expand_groups=[([N], [(14, 0)]), ([15], [(16, 0), (N, 1), (17, 2), (18, 1), (19, 0)])],
        session_overrides=[([], [(20, 0), (21, 1)])], chunk_inputs=[(CHUNKS, 1.0), (0, 64.0)],
    )
    packet = build_pack([session])
    initial = struct.pack("<IIII", 99, 0, 99, 0) * N
    data = (ctypes.c_ubyte * len(initial)).from_buffer_copy(initial)
    indices = [3, 4, 5, 10, 13, 12, 15, 16, 19, 6, 7, 8, 20, 21, 0, 1, 2]
    states = [idx for idx in indices if idx % 13]
    expected = struct.pack(f"<II{len(indices)}II", 1, len(indices), *indices, len(states))
    expected += b"".join(struct.pack("<III", idx, 3, 99) for idx in states)
    assert call(lib, meta, chunks, contents, [data], packet, len(expected)) == (len(expected), expected)
    assert call(lib, meta, chunks, contents, [data], packet, len(expected) - 1)[0] == -2

    # All partial packets must fail without producing partial output or committing history.
    for end in range(len(packet)):
        assert call(lib, meta, chunks, contents, [data], packet[:end], 16)[0] == -1, end

    # The first session reaches its budget before scanning any chunks. The next
    # session must still start at its own header and ignore the full flag's padding.
    first = dict(session, from_tick=0, requested_full=1, forced_chains=[[], [0xffffffff]],
                 expand_flat=[], expand_groups=[], session_overrides=[], chunk_inputs=[(0, 1.0)])
    batch = bytearray(build_pack([first, session]))
    second = len(build_pack([first]))
    batch[second + 9:second + 12] = b"\xff\xff\xff"
    block = struct.pack("<5I", 3, 3, 4, 5, 3)
    block += b"".join(struct.pack("<III", idx, 1, 0) for idx in (3, 4, 5))
    both = struct.pack("<I", 2) + block + expected[4:]
    assert call(lib, meta, chunks, contents, [data, data], batch, len(both)) == (len(both), both)

    # Counts are unsigned words. Even the largest value must fail cleanly when
    # its payload is missing, including in a later session of a valid batch.
    chunk_count = len(batch) - 4 - 8 * len(session["chunk_inputs"])
    for offset in (24, 40, chunk_count):
        broken = batch.copy()
        struct.pack_into("<I", broken, offset, 0xffffffff)
        assert call(lib, meta, chunks, contents, [data, data], broken, len(both))[0] == -1, offset
    assert bytes(data) == initial
    print("direct packet exact bytes and all truncations OK")


def check_steady_chunk(lib, chunks, contents):
    # The same chunk twice must still yield one index per eligible entity, even
    # when the index-only entries share seen words with pending updates.
    session = dict(
        vis_mask=1, from_tick=99, requested_full=0, new_limit=1, enter_limit=1,
        forced_chains=[], expand_mask=1, expand_flat=[], expand_groups=[],
        session_overrides=[], chunk_inputs=[(1, 1.0), (1, 1.0)],
    )
    metadata = bytearray(struct.pack("<IIHBBI", 0, 99, 1, 0, 0, 0) * N)
    history = bytearray(struct.pack("<IIII", 99, 0, 99, 0) * N)
    struct.pack_into("<I", metadata, 101 * 16 + 4, 100)  # modified since the last tick
    struct.pack_into("<I", history, 102 * 16 + 8, 98)  # older acknowledgement
    struct.pack_into("<I", history, 103 * 16 + 4, 99)  # left view since the last tick
    struct.pack_into("<III", history, 104 * 16, 98, 0, 0)  # consumes the entry budget
    struct.pack_into("<I", history, 105 * 16, 98)  # no entry budget left
    # Entries visible on the previous tick do not need entry budget, even
    # when no ACK (or an old one) has arrived in this chunk or the next.
    for idx in (109, 200):
        struct.pack_into("<I", history, idx * 16 + 8, 0)
        struct.pack_into("<I", history, (idx + 1) * 16 + 8, 98)
    metadata[106 * 16 + 10] = 4  # terminating
    struct.pack_into("<I", history, 107 * 16, 100)  # already seen
    struct.pack_into("<H", metadata, 108 * 16 + 8, 3)  # invisible
    meta = (ctypes.c_ubyte * META_BYTES).from_buffer_copy(metadata)
    data = (ctypes.c_ubyte * DATA_BYTES).from_buffer_copy(history)
    indices = [3, 4, 5, 6, 7, 8, 2, 1, *range(100, 105), *range(109, 200)]
    states = [(101, 3, 99), (102, 2, 98), (103, 2, 99), (104, 2, 0), (109, 2, 0), (110, 2, 98)]
    expected = struct.pack(f"<II{len(indices)}II", 1, len(indices), *indices, len(states))
    expected += b"".join(struct.pack("<III", *state) for state in states)
    result = call(lib, meta, chunks, contents, [data], build_pack([session]), len(expected))
    assert result == (len(expected), expected)

    # After the first entry budget is spent, a new chunk can still contain
    # already-visible indices. This is different from a plan starting at tick zero.
    later = dict(session, chunk_inputs=[(1, 1.0), (2, 1.0)])
    continued = [*indices, 0, *range(200, 300)]
    later_states = [*states, (200, 2, 0), (201, 2, 98)]
    expected = struct.pack(f"<II{len(continued)}II", 1, len(continued), *continued, len(later_states))
    expected += b"".join(struct.pack("<III", *state) for state in later_states)
    for new_limit, enter_limit in ((1, 1), (1, 10), (10, 1)):
        limited = dict(later, new_limit=new_limit, enter_limit=enter_limit)
        result = call(lib, meta, chunks, contents, [data], build_pack([limited]), len(expected))
        assert result == (len(expected), expected)

    # A requested full state with a nonzero from-tick still includes previous
    # entities from later chunks even after the entry budget was exhausted.
    full_update = dict(later, requested_full=1)
    expected = struct.pack(f"<II{len(continued)}II", 1, len(continued), *continued, len(continued))
    expected += b"".join(struct.pack("<III", idx, 1, 0) for idx in continued)
    result = call(lib, meta, chunks, contents, [data], build_pack([full_update]), len(expected))
    assert result == (len(expected), expected)

    # Even previously acknowledged indices count as entering at tick zero.
    first = [3, 4, 5, 6, 7, 8, 2, 1, 100]
    for full in (0, 1):
        initial = dict(later, from_tick=0, requested_full=full, enter_limit=len(first))
        expected = struct.pack(f"<II{len(first)}II", 1, len(first), *first, len(first))
        expected += b"".join(struct.pack("<III", idx, 1 if full else 2, 0 if full else 99) for idx in first)
        result = call(lib, meta, chunks, contents, [data], build_pack([initial]), len(expected))
        assert result == (len(expected), expected)

    # At tick zero the missing ACK for 104 spends the last new slot. Even
    # acknowledged indices later in the current chunk cannot be admitted.
    first = [3, 4, 5, 6, 7, 8, 2, 1, *range(100, 105)]
    initial = dict(later, from_tick=0, enter_limit=N)
    expected = struct.pack(f"<II{len(first)}II", 1, len(first), *first, len(first))
    acks = {102: 98, 104: 0}
    expected += b"".join(struct.pack("<III", idx, 2, acks.get(idx, 99)) for idx in first)
    result = call(lib, meta, chunks, contents, [data], build_pack([initial]), len(expected))
    assert result == (len(expected), expected)

    # Empty index and state blocks must not shift the following session.
    empty = (ctypes.c_ubyte * DATA_BYTES).from_buffer_copy(struct.pack("<IIII", 100, 0, 99, 0) * N)
    quiet = dict(session, chunk_inputs=[])
    expected = struct.pack("<11I", 2, 0, 0, 6, 3, 4, 5, 6, 7, 8, 0)
    result = call(lib, meta, chunks, contents, [empty, data], build_pack([session, quiet]), len(expected))
    assert result == (len(expected), expected)
    assert bytes(meta) == metadata and bytes(data) == history


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("lib", nargs="?", default=os.environ.get("PVS_CORE_LIB", "libpvs_core.dylib"))
    parser.add_argument("--threads", type=int, default=8)
    parser.add_argument("--iters", type=int, default=30)
    parser.add_argument("--enter", action="store_true", help="call blood_thread_enter/leave on workers")
    args = parser.parse_args()

    lib = ctypes.CDLL(os.path.abspath(args.lib))
    lib.pvs_core_abi_version.restype = ctypes.c_uint32
    lib.pvs_core_plan_direct.argtypes = [
        ctypes.c_uint64,
        ctypes.c_uint32,
        ctypes.c_uint64,
        ctypes.c_uint64,
        ctypes.c_uint32,
        ctypes.c_uint64,
        ctypes.c_uint32,
        ctypes.c_void_p,
        ctypes.c_size_t,
        ctypes.c_void_p,
        ctypes.c_size_t,
    ]
    lib.pvs_core_plan_direct.restype = ctypes.c_int64
    lib.pvs_core_assemble_direct.argtypes = [
        ctypes.c_uint32,
        ctypes.c_uint32,
        ctypes.c_uint32,
        ctypes.c_uint8,
        ctypes.c_void_p,
        ctypes.c_size_t,
        ctypes.c_uint64,
        ctypes.c_uint32,
        ctypes.c_uint64,
        ctypes.c_uint32,
        ctypes.c_void_p,
        ctypes.c_size_t,
        ctypes.c_void_p,
        ctypes.c_size_t,
    ]
    lib.pvs_core_assemble_direct.restype = ctypes.c_int64
    lib.blood_thread_enter.restype = ctypes.c_int32
    lib.blood_thread_leave.restype = None
    version = lib.pvs_core_abi_version()
    assert version == 3, version

    meta_buf = build_meta()
    chunks_buf, contents_values = build_chunks()
    meta = (ctypes.c_ubyte * len(meta_buf)).from_buffer_copy(meta_buf)
    chunks = (ctypes.c_ubyte * len(chunks_buf)).from_buffer_copy(chunks_buf)
    contents = (ctypes.c_uint32 * len(contents_values))(*contents_values)
    check_direct_packet(lib, meta, chunks, contents)
    check_steady_chunk(lib, chunks, contents)

    initial = initial_data()
    initial_buf = (ctypes.c_ubyte * DATA_BYTES).from_buffer_copy(initial)
    session_count = 4
    sessions = [session_inputs(i) for i in range(session_count)]

    # Per-session references. Planning is read-only; LastSeen is committed only after success.
    ref_outputs = []
    ref_data = []
    for i in range(session_count):
        data = (ctypes.c_ubyte * DATA_BYTES).from_buffer_copy(initial)
        packed = build_pack([sessions[i]])
        written, out = call(lib, meta, chunks, contents, [data], packed, OUT_LEN)
        assert written > 0, (i, written)
        assert bytes(data) == initial, "plan_direct must not mutate PvsData"
        ref_outputs.append(split_sessions(out, 1)[0])
        commit_plan(out, [data], 100)
        ref_data.append(bytes(data))

    # Batch output must match per-session output and batch commit must match per-session commit.
    batch_data = [(ctypes.c_ubyte * DATA_BYTES).from_buffer_copy(initial) for _ in range(session_count)]
    written, batch_out = call(lib, meta, chunks, contents, batch_data, build_pack(sessions), OUT_LEN)
    assert written > 0, written
    assert split_sessions(batch_out, session_count) == ref_outputs
    assert all(bytes(d) == initial for d in batch_data), "batch plan_direct must not mutate PvsData"
    commit_plan(batch_out, batch_data, 100)
    assert [bytes(d) for d in batch_data] == ref_data
    print(f"batch vs per-session parity OK ({written} bytes, {session_count} sessions)")

    # -2 leaves all sessions untouched (nothing to roll back), then retry commits correctly.
    rollback_data = [(ctypes.c_ubyte * DATA_BYTES).from_buffer_copy(initial) for _ in range(session_count)]
    for limit in (0, 8, len(batch_out) - 1):
        written, _ = call(lib, meta, chunks, contents, rollback_data, build_pack(sessions), limit)
        assert written == -2, written
        assert [bytes(d) for d in rollback_data] == [initial] * session_count
    written, retry_out = call(lib, meta, chunks, contents, rollback_data, build_pack(sessions), len(batch_out))
    assert written > 0 and retry_out == batch_out
    assert [bytes(d) for d in rollback_data] == [initial] * session_count
    commit_plan(retry_out, rollback_data, 100)
    assert [bytes(d) for d in rollback_data] == ref_data

    single_data = [(ctypes.c_ubyte * DATA_BYTES).from_buffer_copy(initial)]
    single_pack = build_pack([sessions[1]])
    written, _ = call(lib, meta, chunks, contents, single_data, single_pack, 8)
    assert written == -2, written
    assert bytes(single_data[0]) == initial
    written, retry_single = call(lib, meta, chunks, contents, single_data, single_pack, OUT_LEN)
    assert written > 0
    assert split_sessions(retry_single, 1)[0] == ref_outputs[1]
    assert bytes(single_data[0]) == initial
    commit_plan(retry_single, single_data, 100)
    assert bytes(single_data[0]) == ref_data[1]
    print("-2 retry + deferred commit OK (batch and per-session)")

    # Budget cut inside a nested branch must match recursive traversal semantics:
    # failure at depth 1 skips the rest of that node's siblings/subtree, resumes at depth 0.
    nested_nodes = [
        (100, 0), (101, 1), (102, 2), (103, 3), (104, 4),
        (105, 1), (106, 2), (107, 0), (108, 1), (109, 2), (110, 3),
    ]
    nested_session = {
        "vis_mask": 1,
        "from_tick": 99,
        "requested_full": 0,
        "new_limit": 1_000_000,
        "enter_limit": 7,
        "forced_chains": [],
        "expand_mask": 1,
        "expand_flat": [],
        "expand_groups": [([], nested_nodes)],
        "session_overrides": [],
        "chunk_inputs": [],
    }
    nested_data = (ctypes.c_ubyte * DATA_BYTES).from_buffer_copy(initial)
    written, nested_out = call(lib, meta, chunks, contents, [nested_data], build_pack([nested_session]), OUT_LEN)
    assert written > 0, written
    assert decode_plan(nested_out) == [[3, 4, 5, 100, 101, 102, 103, 104]], decode_plan(nested_out)
    assert bytes(nested_data) == initial, "nested budget plan must be read-only"
    print("nested budget-cut traversal OK")

    # Concurrent calls share meta/chunks/contents; each worker owns data/pack/out.
    errors = []
    barrier = threading.Barrier(args.threads + 1)

    def worker(tid):
        try:
            data = (ctypes.c_ubyte * DATA_BYTES).from_buffer_copy(initial)
            packed = build_pack([sessions[tid % session_count]])
            ref = ref_outputs[tid % session_count]
            if args.enter:
                rc = lib.blood_thread_enter()
                if rc != 0:
                    raise RuntimeError(f"blood_thread_enter returned {rc}")
            try:
                barrier.wait(timeout=10)
                for it in range(args.iters):
                    ctypes.memmove(data, initial_buf, DATA_BYTES)
                    written, out = call(lib, meta, chunks, contents, [data], packed, OUT_LEN)
                    if written <= 0 or split_sessions(out, 1)[0] != ref:
                        raise RuntimeError(f"tid={tid} it={it} output mismatch (written={written})")
                    if bytes(data) != initial:
                        raise RuntimeError(f"tid={tid} it={it} planner mutated data")
                    commit_plan(out, [data], 100)
                    if bytes(data) != ref_data[tid % session_count]:
                        raise RuntimeError(f"tid={tid} it={it} committed data mismatch")
            finally:
                if args.enter:
                    lib.blood_thread_leave()
        except Exception as exc:  # noqa: BLE001
            errors.append(repr(exc))
            try:
                barrier.abort()
            except Exception:  # noqa: BLE001
                pass

    threads = [threading.Thread(target=worker, args=(i,), daemon=True) for i in range(args.threads)]
    t0 = time.monotonic()
    for t in threads:
        t.start()
    try:
        barrier.wait(timeout=10)
    except Exception as exc:  # noqa: BLE001
        print("barrier error:", exc)
    for t in threads:
        t.join(timeout=120)
    elapsed = time.monotonic() - t0
    alive = sum(t.is_alive() for t in threads)
    if errors or alive:
        for e in errors[:10]:
            print("ERR", e)
        print(f"FAILED errors={len(errors)} alive={alive}")
        return 1
    print(
        f"concurrency OK: threads={args.threads} iters={args.iters} "
        f"calls={args.threads * args.iters} enter={args.enter} dt={elapsed:.3f}s"
    )

    test_assemble_direct(lib, args.threads, args.iters, args.enter)
    return 0
    return 0


def encode_varint32(v):
    out = bytearray()
    while v >= 128:
        out.append((v & 127) | 128)
        v >>= 7
    out.append(v)
    return bytes(out)


def encode_zigzag_i32(v):
    zz = ((v << 1) ^ (v >> 31)) & 0xFFFFFFFF
    return encode_varint32(zz)


def test_assemble_direct(lib, threads_count, iters, use_enter):
    # Test NetSerializer wire layout:
    # EntityDeletions, EntityStates, ForceSendReliably, FromSequence, LastProcessedInput, PlayerStates, ToSequence
    del_ids = [7, 150, -3]
    deletions = encode_varint32(len(del_ids) + 1) + b"".join(encode_zigzag_i32(x) for x in del_ids)
    player_payload = b"\x02\xaa\xbb\xcc\xdd"
    frag_blobs = [
        b"\x10hello",
        b"",  # zero-length fragment must be skipped
        b"\x20world-fragment-0123456789" * 4,
        b"\x30last",
    ]
    task_ids_list = [0, -1, 1, 2, -1, 3]
    kept = [frag_blobs[0], frag_blobs[2], frag_blobs[3]]
    expected = (
        deletions
        + encode_varint32(len(kept) + 1)
        + b"".join(kept)
        + b"\x00"
        + encode_varint32(99)
        + encode_varint32(42)
        + player_payload
        + encode_varint32(100)
    )

    del_buf = (ctypes.c_ubyte * len(deletions)).from_buffer_copy(deletions)
    ps_buf = (ctypes.c_ubyte * len(player_payload)).from_buffer_copy(player_payload)
    frag_mem = []
    frag_table = (ctypes.c_ubyte * (len(frag_blobs) * 16))()
    for i, blob in enumerate(frag_blobs):
        if blob:
            b = (ctypes.c_ubyte * len(blob)).from_buffer_copy(blob)
            frag_mem.append(b)
            struct.pack_into("<QII", frag_table, i * 16, ctypes.addressof(b), len(blob), 0)
        else:
            struct.pack_into("<QII", frag_table, i * 16, 0, 0, 0)
    ids_buf = (ctypes.c_int32 * len(task_ids_list))(*task_ids_list)

    def call_asm(d_buf, d_len, f_ptr, f_len, i_ptr, i_len, p_buf, p_len, out_len, force=0):
        out = (ctypes.c_ubyte * max(out_len, 1))()
        written = lib.pvs_core_assemble_direct(
            99, 100, 42, force,
            d_buf, d_len,
            f_ptr, f_len,
            i_ptr, i_len,
            p_buf, p_len,
            ctypes.addressof(out), out_len,
        )
        return written, (bytes(out[:written]) if written > 0 else b"")

    # Exact fit and -2 retry at expected - 1.
    rc, _ = call_asm(
        ctypes.addressof(del_buf), len(deletions),
        ctypes.addressof(frag_table), len(frag_blobs),
        ctypes.addressof(ids_buf), len(task_ids_list),
        ctypes.addressof(ps_buf), len(player_payload),
        len(expected) - 1,
    )
    assert rc == -2, rc

    rc, actual = call_asm(
        ctypes.addressof(del_buf), len(deletions),
        ctypes.addressof(frag_table), len(frag_blobs),
        ctypes.addressof(ids_buf), len(task_ids_list),
        ctypes.addressof(ps_buf), len(player_payload),
        len(expected),
    )
    assert rc == len(expected) and actual == expected, (rc, len(expected))

    # Empty task list (NULL task_ids_ptr, count 0).
    empty_expected = (
        deletions + encode_varint32(1) + b"\x01" + encode_varint32(99) + encode_varint32(42)
        + player_payload + encode_varint32(100)
    )
    rc, actual = call_asm(
        ctypes.addressof(del_buf), len(deletions),
        0, 0, 0, 0,
        ctypes.addressof(ps_buf), len(player_payload),
        len(empty_expected), force=1,
    )
    assert rc == len(empty_expected) and actual == empty_expected, (rc, len(empty_expected))

    # Error paths: out-of-range task_id, empty deletions, empty player_states.
    bad_ids = (ctypes.c_int32 * 1)(len(frag_blobs))
    rc, _ = call_asm(
        ctypes.addressof(del_buf), len(deletions),
        ctypes.addressof(frag_table), len(frag_blobs),
        ctypes.addressof(bad_ids), 1,
        ctypes.addressof(ps_buf), len(player_payload),
        256,
    )
    assert rc == -1, rc

    rc, _ = call_asm(
        None, 0,
        ctypes.addressof(frag_table), len(frag_blobs),
        ctypes.addressof(ids_buf), len(task_ids_list),
        ctypes.addressof(ps_buf), len(player_payload),
        256,
    )
    assert rc == -1, rc

    rc, _ = call_asm(
        ctypes.addressof(del_buf), len(deletions),
        ctypes.addressof(frag_table), len(frag_blobs),
        ctypes.addressof(ids_buf), len(task_ids_list),
        None, 0,
        256,
    )
    assert rc == -1, rc

    # Concurrent assembly sharing read-only deletions + frag_table.
    errors = []
    barrier = threading.Barrier(threads_count + 1)

    def asm_worker(tid):
        try:
            local_ids = (ctypes.c_int32 * len(task_ids_list))(*task_ids_list)
            out = (ctypes.c_ubyte * (len(expected) + 64))()
            if use_enter:
                rc_e = lib.blood_thread_enter()
                if rc_e != 0:
                    raise RuntimeError(f"blood_thread_enter returned {rc_e}")
            try:
                barrier.wait(timeout=10)
                for it in range(iters):
                    rc_a = lib.pvs_core_assemble_direct(
                        99, 100, 42, 0,
                        ctypes.addressof(del_buf), len(deletions),
                        ctypes.addressof(frag_table), len(frag_blobs),
                        ctypes.addressof(local_ids), len(task_ids_list),
                        ctypes.addressof(ps_buf), len(player_payload),
                        ctypes.addressof(out), len(out),
                    )
                    if rc_a != len(expected) or bytes(out[:rc_a]) != expected:
                        raise RuntimeError(f"asm tid={tid} it={it} mismatch rc={rc_a}")
            finally:
                if use_enter:
                    lib.blood_thread_leave()
        except Exception as exc:  # noqa: BLE001
            errors.append(repr(exc))
            try:
                barrier.abort()
            except Exception:  # noqa: BLE001
                pass

    threads = [threading.Thread(target=asm_worker, args=(i,), daemon=True) for i in range(threads_count)]
    for t in threads:
        t.start()
    barrier.wait(timeout=10)
    for t in threads:
        t.join(timeout=120)
    assert not errors and not any(t.is_alive() for t in threads), errors
    print(f"assemble_direct OK (layout, -2 retry, -1 validation, concurrency threads={threads_count} iters={iters})")


if __name__ == "__main__":
    sys.exit(main())
