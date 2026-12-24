#!/usr/bin/env python3
"""Focused ABI 2 tests for pvs_core_plan_direct.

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
    pack_buf = (ctypes.c_ubyte * len(pack)).from_buffer_copy(pack)
    out = (ctypes.c_ubyte * max(out_len, 1))()
    written = lib.pvs_core_plan_direct(
        ctypes.addressof(meta),
        N,
        ctypes.addressof(data_ptrs),
        ctypes.addressof(chunks),
        CHUNKS,
        ctypes.addressof(contents),
        N,
        ctypes.addressof(pack_buf),
        len(pack),
        ctypes.addressof(out),
        out_len,
    )
    if written <= 0:
        return written, b""
    return written, bytes(out[:written])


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
    lib.blood_thread_enter.restype = ctypes.c_int32
    lib.blood_thread_leave.restype = None
    version = lib.pvs_core_abi_version()
    assert version == 2, version

    meta_buf = build_meta()
    chunks_buf, contents_values = build_chunks()
    meta = (ctypes.c_ubyte * len(meta_buf)).from_buffer_copy(meta_buf)
    chunks = (ctypes.c_ubyte * len(chunks_buf)).from_buffer_copy(chunks_buf)
    contents = (ctypes.c_uint32 * len(contents_values))(*contents_values)

    initial = initial_data()
    initial_buf = (ctypes.c_ubyte * DATA_BYTES).from_buffer_copy(initial)
    session_count = 4
    sessions = [session_inputs(i) for i in range(session_count)]

    # Per-session references.
    ref_outputs = []
    ref_data = []
    for i in range(session_count):
        data = (ctypes.c_ubyte * DATA_BYTES).from_buffer_copy(initial)
        packed = build_pack([sessions[i]])
        written, out = call(lib, meta, chunks, contents, [data], packed, OUT_LEN)
        assert written > 0, (i, written)
        ref_outputs.append(split_sessions(out, 1)[0])
        ref_data.append(bytes(data))

    # Batch output must match per-session output.
    batch_data = [(ctypes.c_ubyte * DATA_BYTES).from_buffer_copy(initial) for _ in range(session_count)]
    written, batch_out = call(lib, meta, chunks, contents, batch_data, build_pack(sessions), OUT_LEN)
    assert written > 0, written
    assert split_sessions(batch_out, session_count) == ref_outputs
    assert [bytes(d) for d in batch_data] == ref_data
    print(f"batch vs per-session parity OK ({written} bytes, {session_count} sessions)")

    # -2 must roll back LastSeen for all sessions, then retry with a larger buffer.
    rollback_data = [(ctypes.c_ubyte * DATA_BYTES).from_buffer_copy(initial) for _ in range(session_count)]
    written, _ = call(lib, meta, chunks, contents, rollback_data, build_pack(sessions), 8)
    assert written == -2, written
    assert [bytes(d) for d in rollback_data] == [initial] * session_count
    written, retry_out = call(lib, meta, chunks, contents, rollback_data, build_pack(sessions), OUT_LEN)
    assert written > 0 and retry_out == batch_out
    assert [bytes(d) for d in rollback_data] == ref_data

    single_data = [(ctypes.c_ubyte * DATA_BYTES).from_buffer_copy(initial)]
    single_pack = build_pack([sessions[1]])
    written, _ = call(lib, meta, chunks, contents, single_data, single_pack, 8)
    assert written == -2, written
    assert bytes(single_data[0]) == initial
    written, retry_single = call(lib, meta, chunks, contents, single_data, single_pack, OUT_LEN)
    assert written > 0
    assert split_sessions(retry_single, 1)[0] == ref_outputs[1]
    assert bytes(single_data[0]) == ref_data[1]
    print("-2 rollback + retry OK (batch and per-session)")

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
                    if bytes(data) != ref_data[tid % session_count]:
                        raise RuntimeError(f"tid={tid} it={it} data mismatch")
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
    return 0


if __name__ == "__main__":
    sys.exit(main())
