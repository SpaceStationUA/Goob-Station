#!/usr/bin/env python3
# SPDX-License-Identifier: AGPL-3.0-or-later
"""Compare Blood BVH construction and query order, then measure the native calls."""

import ctypes as c
import random
import statistics
import sys
import time

import physics_stress as scene


def measure(label, funcs, args, iterations):
    samples = [[], []]
    ref = c.byref(args)
    for i in (0, 1, 1, 0) * 5:
        fn = funcs[i]
        assert fn(ref) == scene.STATUS_OK
        start = time.process_time_ns()
        for _ in range(iterations):
            result = fn(ref)
        samples[i].append((time.process_time_ns() - start) / (iterations * 1000))
        assert result == scene.STATUS_OK
    before, after = map(statistics.median, samples)
    print(f"Blood BVH {label}: median CPU us/call {before:.2f} -> {after:.2f} "
          f"({100 * (after / before - 1):+.1f}%)")


def batch(libs, buf, radius):
    rng = random.Random(424242)
    n = 350
    cap = 200000
    x = [rng.uniform(0, 900) for _ in range(n)]
    y = [rng.uniform(0, 300) for _ in range(n)]
    coords = [(c.c_float * n)(*(v + d for v in vs))
              for d in (-radius, radius) for vs in (x, y)]
    layers = (c.c_uint32 * n)(*(rng.getrandbits(32) for _ in range(n)))
    masks = (c.c_uint32 * n)(*(rng.getrandbits(32) for _ in range(n)))
    entities = (c.c_uint32 * n)(*(rng.choice(buf.scene.entity_ids) for _ in range(n)))
    indices = (c.c_uint32 * cap)()
    payloads = (c.c_uint32 * cap)()
    count = c.c_uint32()
    args = scene.RawBvhBatchQueryArgs(
        nodes_ptr=c.addressof(buf.nodes), leaf_entity_ids_ptr=c.addressof(buf.leaf_entity_ids),
        q_min_x_ptr=c.addressof(coords[0]), q_min_y_ptr=c.addressof(coords[1]),
        q_max_x_ptr=c.addressof(coords[2]), q_max_y_ptr=c.addressof(coords[3]),
        q_layers_ptr=c.addressof(layers), q_masks_ptr=c.addressof(masks),
        q_entity_ids_ptr=c.addressof(entities), out_query_indices_ptr=c.addressof(indices),
        out_payload_ids_ptr=c.addressof(payloads), out_pair_count_ptr=c.addressof(count),
        query_count=n, query_start=0, query_end=n, node_count=buf.out_node_count.value,
        filter_mode=scene.BVH_FILTER_SHOULD_COLLIDE, out_cap=cap,
    )
    funcs = [lib.physics_core_bvh_query_batch for lib in libs]

    def query(fn):
        c.memset(indices, 0xFF, c.sizeof(indices))
        c.memset(payloads, 0xFF, c.sizeof(payloads))
        assert fn(c.byref(args)) == scene.STATUS_OK
        return count.value, bytes(indices), bytes(payloads)

    for mode in (scene.BVH_FILTER_NONE, scene.BVH_FILTER_HARD_ONLY, scene.BVH_FILTER_SHOULD_COLLIDE):
        args.filter_mode = mode
        assert query(funcs[0]) == query(funcs[1]), (mode, radius)
    measure(f"{n} queries radius {radius} ({count.value} hits)", funcs, args, 50)


def main():
    libs = [scene.load_lib(path) for path in sys.argv[1:]]
    builds = [lib.physics_core_bvh_build for lib in libs]
    for n in [*range(1, 65), 127, 511, 1024, 4096, 30000]:
        world = scene.BvhScene(n, seed=20261226 + n, scaled=n > 1024)
        buffers = [scene.BvhBuffers(world) for _ in builds]
        for build, buf in zip(builds, buffers):
            assert build(c.byref(buf.build_args())) == scene.STATUS_OK
            buf.validate_tree()
        assert bytes(buffers[0].nodes) == bytes(buffers[1].nodes), n
        if n in (64, 1024, 30000):
            measure(f"build {n} leaves", builds, buf.build_args(), max(1, 30000 // n))
    print("69 BVH builds matched byte for byte")
    for radius in (0.5, 4, 20):
        batch(libs, buf, radius)


if __name__ == "__main__":
    main()
