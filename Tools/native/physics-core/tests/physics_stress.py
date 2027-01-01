#!/usr/bin/env python3
"""ABI layout, BVH/solver parity, validation, concurrency and benchmark tests for libphysics_core."""
import copy
import ctypes
import math
import os
import random
import re
import struct
import sys
import threading
import time

STATUS_OK = 0
STATUS_OVERFLOW = 1
STATUS_FALLBACK = 2
STATUS_INVALID_ARGS = -1

TAG_LEAF = 1
TAG_HAS_HARD = 2

BVH_FILTER_NONE = 0
BVH_FILTER_SHOULD_COLLIDE = 1
BVH_FILTER_HARD_ONLY = 2

BODY_TYPE_KINEMATIC = 0
BODY_TYPE_KINEMATIC_CONTROLLER = 2
BODY_TYPE_STATIC = 4
BODY_TYPE_DYNAMIC = 8

BODY_FLAG_IGNORE_GRAVITY = 1
BODY_FLAG_SLEEPING_ALLOWED = 2

ISLAND_LONE = 1

MANIFOLD_INVALID = 0
MANIFOLD_CIRCLES = 1
MANIFOLD_FACE_A = 2
MANIFOLD_FACE_B = 3

LINEAR_SLOP = 0.005
K_MAX_CONDITION_NUMBER = 1000.0

SENTINEL_U32 = 0xDEAD0000
SENTINEL_F32 = -777.25

_F32 = struct.Struct("<f")


def f32(x):
    return _F32.unpack(_F32.pack(float(x)))[0]


def F_add(a, b):
    return f32(a + b)


def F_sub(a, b):
    return f32(a - b)


def F_mul(a, b):
    return f32(a * b)


def F_div(a, b):
    return f32(a / b)


def F_sqrt(a):
    return f32(math.sqrt(a))


def F_cos(a):
    return f32(math.cos(a))


def F_sin(a):
    return f32(math.sin(a))


def F_abs(a):
    return f32(abs(a))


def F_min(a, b):
    return a if a < b else b


def F_max(a, b):
    return a if a > b else b


def F_clamp(x, lo, hi):
    if x < lo:
        return lo
    if x > hi:
        return hi
    return x


class BvhNode(ctypes.Structure):
    _fields_ = [
        ("min_x", ctypes.c_float),
        ("min_y", ctypes.c_float),
        ("max_x", ctypes.c_float),
        ("max_y", ctypes.c_float),
        ("right_or_leaf", ctypes.c_uint32),
        ("tag", ctypes.c_uint32),
        ("layer", ctypes.c_uint32),
        ("mask", ctypes.c_uint32),
    ]


class RawBvhBuildArgs(ctypes.Structure):
    _fields_ = [
        ("leaf_min_x_ptr", ctypes.c_uint64),
        ("leaf_min_y_ptr", ctypes.c_uint64),
        ("leaf_max_x_ptr", ctypes.c_uint64),
        ("leaf_max_y_ptr", ctypes.c_uint64),
        ("leaf_payload_ids_ptr", ctypes.c_uint64),
        ("leaf_layers_ptr", ctypes.c_uint64),
        ("leaf_masks_ptr", ctypes.c_uint64),
        ("leaf_flags_ptr", ctypes.c_uint64),
        ("scratch_indices_ptr", ctypes.c_uint64),
        ("scratch_centroids_x_ptr", ctypes.c_uint64),
        ("scratch_centroids_y_ptr", ctypes.c_uint64),
        ("out_nodes_ptr", ctypes.c_uint64),
        ("out_node_count_ptr", ctypes.c_uint64),
        ("leaf_count", ctypes.c_uint32),
        ("node_cap", ctypes.c_uint32),
    ]


class RawBvhQueryArgs(ctypes.Structure):
    _fields_ = [
        ("nodes_ptr", ctypes.c_uint64),
        ("leaf_entity_ids_ptr", ctypes.c_uint64),
        ("out_payload_ids_ptr", ctypes.c_uint64),
        ("out_count_ptr", ctypes.c_uint64),
        ("q_min_x", ctypes.c_float),
        ("q_min_y", ctypes.c_float),
        ("q_max_x", ctypes.c_float),
        ("q_max_y", ctypes.c_float),
        ("q_layer", ctypes.c_uint32),
        ("q_mask", ctypes.c_uint32),
        ("q_entity_id", ctypes.c_uint32),
        ("filter_mode", ctypes.c_uint32),
        ("node_count", ctypes.c_uint32),
        ("out_cap", ctypes.c_uint32),
    ]


class RawBvhBatchQueryArgs(ctypes.Structure):
    _fields_ = [
        ("nodes_ptr", ctypes.c_uint64),
        ("leaf_entity_ids_ptr", ctypes.c_uint64),
        ("q_min_x_ptr", ctypes.c_uint64),
        ("q_min_y_ptr", ctypes.c_uint64),
        ("q_max_x_ptr", ctypes.c_uint64),
        ("q_max_y_ptr", ctypes.c_uint64),
        ("q_layers_ptr", ctypes.c_uint64),
        ("q_masks_ptr", ctypes.c_uint64),
        ("q_entity_ids_ptr", ctypes.c_uint64),
        ("out_query_indices_ptr", ctypes.c_uint64),
        ("out_payload_ids_ptr", ctypes.c_uint64),
        ("out_pair_count_ptr", ctypes.c_uint64),
        ("query_count", ctypes.c_uint32),
        ("query_start", ctypes.c_uint32),
        ("query_end", ctypes.c_uint32),
        ("node_count", ctypes.c_uint32),
        ("filter_mode", ctypes.c_uint32),
        ("out_cap", ctypes.c_uint32),
    ]


class RawContactScratch(ctypes.Structure):
    _fields_ = [
        ("normal_x", ctypes.c_float),
        ("normal_y", ctypes.c_float),
        ("friction", ctypes.c_float),
        ("tangent_speed", ctypes.c_float),
        ("inv_mass_a", ctypes.c_float),
        ("inv_mass_b", ctypes.c_float),
        ("inv_i_a", ctypes.c_float),
        ("inv_i_b", ctypes.c_float),
        ("point0_rel_a_x", ctypes.c_float),
        ("point0_rel_a_y", ctypes.c_float),
        ("point0_rel_b_x", ctypes.c_float),
        ("point0_rel_b_y", ctypes.c_float),
        ("point0_normal_mass", ctypes.c_float),
        ("point0_tangent_mass", ctypes.c_float),
        ("point0_velocity_bias", ctypes.c_float),
        ("point0_normal_impulse", ctypes.c_float),
        ("point0_tangent_impulse", ctypes.c_float),
        ("point1_rel_a_x", ctypes.c_float),
        ("point1_rel_a_y", ctypes.c_float),
        ("point1_rel_b_x", ctypes.c_float),
        ("point1_rel_b_y", ctypes.c_float),
        ("point1_normal_mass", ctypes.c_float),
        ("point1_tangent_mass", ctypes.c_float),
        ("point1_velocity_bias", ctypes.c_float),
        ("point1_normal_impulse", ctypes.c_float),
        ("point1_tangent_impulse", ctypes.c_float),
        ("k_x", ctypes.c_float),
        ("k_y", ctypes.c_float),
        ("k_z", ctypes.c_float),
        ("k_w", ctypes.c_float),
        ("normal_mass_x", ctypes.c_float),
        ("normal_mass_y", ctypes.c_float),
        ("normal_mass_z", ctypes.c_float),
        ("normal_mass_w", ctypes.c_float),
        ("index_a", ctypes.c_uint32),
        ("index_b", ctypes.c_uint32),
        ("effective_point_count", ctypes.c_uint32),
        ("_pad0", ctypes.c_uint32),
    ]


ISLAND_FIELDS = [
    "island_body_offsets_ptr", "island_body_counts_ptr",
    "island_contact_offsets_ptr", "island_contact_counts_ptr",
    "island_flags_ptr", "out_island_pos_solved_ptr",
]
BODY_PTR_FIELDS = [
    "body_pos_x_ptr", "body_pos_y_ptr", "body_angle_ptr",
    "body_lin_vel_x_ptr", "body_lin_vel_y_ptr", "body_ang_vel_ptr",
    "body_local_center_x_ptr", "body_local_center_y_ptr",
    "body_force_x_ptr", "body_force_y_ptr", "body_torque_ptr",
    "body_inv_mass_ptr", "body_inv_i_ptr", "body_lin_damp_ptr",
    "body_ang_damp_ptr", "body_sleep_time_ptr", "body_type_ptr",
    "body_flags_ptr", "out_sleep_status_ptr",
]
FINALISE_PTR_FIELDS = [
    "body_parent_rot_ptr", "body_parent_inv_m11_ptr", "body_parent_inv_m12_ptr",
    "body_parent_inv_m21_ptr", "body_parent_inv_m22_ptr",
    "body_parent_inv_m31_ptr", "body_parent_inv_m32_ptr",
    "body_orig_local_pos_x_ptr", "body_orig_local_pos_y_ptr",
    "body_orig_local_rot_ptr", "body_has_parent_ptr",
    "out_solved_pos_x_ptr", "out_solved_pos_y_ptr", "out_solved_angle_ptr",
]
CONTACT_PTR_FIELDS = [
    "c_index_a_ptr", "c_index_b_ptr", "c_inv_mass_a_ptr", "c_inv_mass_b_ptr",
    "c_inv_i_a_ptr", "c_inv_i_b_ptr", "c_friction_ptr", "c_restitution_ptr",
    "c_tangent_speed_ptr", "c_radius_a_ptr", "c_radius_b_ptr",
    "c_local_normal_x_ptr", "c_local_normal_y_ptr",
    "c_local_point_x_ptr", "c_local_point_y_ptr",
    "c_point0_local_x_ptr", "c_point0_local_y_ptr",
    "c_point1_local_x_ptr", "c_point1_local_y_ptr",
    "c_point0_normal_impulse_ptr", "c_point0_tangent_impulse_ptr",
    "c_point1_normal_impulse_ptr", "c_point1_tangent_impulse_ptr",
    "c_manifold_type_ptr", "c_point_count_ptr",
]
SCALAR_F32_FIELDS = [
    "gravity_x", "gravity_y", "frame_time", "dt_ratio", "inv_dt",
    "max_linear_correction", "max_angular_correction",
    "max_translation", "max_rotation", "velocity_threshold", "baumgarte",
    "linear_slop", "linear_tol_sqr", "angular_tol_sqr", "time_to_sleep",
]
SCALAR_U32_FIELDS = [
    "velocity_iterations", "position_iterations", "warm_starting",
    "sleep_allowed", "prediction", "do_finalise",
    "island_start", "island_end", "total_islands", "total_bodies",
    "total_contacts", "scratch_contact_cap",
]


class RawIslandSolveArgs(ctypes.Structure):
    _fields_ = (
        [(name, ctypes.c_uint64) for name in
         ISLAND_FIELDS + BODY_PTR_FIELDS + FINALISE_PTR_FIELDS +
         CONTACT_PTR_FIELDS + ["scratch_contacts_ptr"]]
        + [(name, ctypes.c_float) for name in SCALAR_F32_FIELDS]
        + [(name, ctypes.c_uint32) for name in SCALAR_U32_FIELDS]
        + [("_pad0", ctypes.c_uint32)]
    )


def check_header(header_path):
    assert os.path.exists(header_path), f"missing generated header: {header_path}"
    text = open(header_path).read()
    expected = {
        "physics_core_BvhNode": (32, 4),
        "physics_core_RawContactScratch": (152, 4),
        "physics_core_RawBvhBuildArgs": (112, 8),
        "physics_core_RawBvhQueryArgs": (72, 8),
        "physics_core_RawBvhBatchQueryArgs": (120, 8),
        "physics_core_RawIslandSolveArgs": (632, 8),
    }
    for name, (size, align) in expected.items():
        m = re.search(
            r"_Static_assert\(sizeof\(" + re.escape(name) + r"\) == (\d+),",
            text,
        )
        assert m, f"missing size static assert for {name}"
        assert int(m.group(1)) == size, (name, m.group(1), size)
        m2 = re.search(
            r"_Static_assert\(_Alignof\(" + re.escape(name) + r"\) == (\d+),",
            text,
        )
        assert m2, f"missing alignment static assert for {name}"
        assert int(m2.group(1)) == align, (name, m2.group(1), align)
    assert "physics_core_abi_version" in text
    assert "physics_core_bvh_build" in text
    assert "physics_core_bvh_query_aabb" in text
    assert "physics_core_bvh_query_batch" in text
    assert "physics_core_solve_islands" in text
    assert ctypes.sizeof(BvhNode) == 32
    assert ctypes.sizeof(RawContactScratch) == 152
    assert ctypes.sizeof(RawBvhBuildArgs) == 112
    assert ctypes.sizeof(RawBvhQueryArgs) == 72
    assert ctypes.sizeof(RawBvhBatchQueryArgs) == 120
    assert ctypes.sizeof(RawIslandSolveArgs) == 632


def load_lib(lib_path):
    lib = ctypes.CDLL(lib_path)
    lib.physics_core_abi_version.argtypes = []
    lib.physics_core_abi_version.restype = ctypes.c_uint32
    for fn_name, arg_type in [
        ("physics_core_bvh_build", RawBvhBuildArgs),
        ("physics_core_bvh_query_aabb", RawBvhQueryArgs),
        ("physics_core_bvh_query_batch", RawBvhBatchQueryArgs),
        ("physics_core_solve_islands", RawIslandSolveArgs),
    ]:
        fn = getattr(lib, fn_name)
        fn.argtypes = [ctypes.POINTER(arg_type)]
        fn.restype = ctypes.c_int32
    lib.physics_core_abi_layout_probe.argtypes = [ctypes.c_void_p, ctypes.c_void_p]
    lib.physics_core_abi_layout_probe.restype = ctypes.c_uint32
    return lib


# ---------------------------------------------------------------------------
# BVH tests
# ---------------------------------------------------------------------------

class BvhScene:
    def __init__(self, n, seed=1234, scaled=True):
        rng = random.Random(seed)
        self.n = n
        self.min_x = [0.0] * n
        self.min_y = [0.0] * n
        self.max_x = [0.0] * n
        self.max_y = [0.0] * n
        self.payload = [0] * n
        self.layer = [0] * n
        self.mask = [0] * n
        self.flags = [0] * n
        for i in range(n):
            if scaled:
                gx = (i % 300) * 3.0 + rng.uniform(-15.0, 15.0)
                gy = (i // 300) * 3.0 + rng.uniform(-15.0, 15.0)
                hw = 0.2 + rng.random() * 2.5
                hh = 0.2 + rng.random() * 2.5
            else:
                gx = rng.uniform(-50.0, 50.0)
                gy = rng.uniform(-50.0, 50.0)
                hw = 0.01 + rng.random() * 4.0
                hh = 0.01 + rng.random() * 4.0
            self.min_x[i] = f32(gx - hw)
            self.min_y[i] = f32(gy - hh)
            self.max_x[i] = f32(gx + hw)
            self.max_y[i] = f32(gy + hh)
            self.payload[i] = i
            self.layer[i] = rng.getrandbits(32) if rng.random() < 0.9 else (1 << (i % 32))
            self.mask[i] = rng.getrandbits(32) if rng.random() < 0.9 else 0
            self.flags[i] = 1 if rng.random() < 0.35 else 0
        # Add a few degenerate AABBs and duplicate payload spaces.
        if n >= 8:
            self.min_x[0] = self.max_x[0] = 0.0
            self.min_y[0] = self.max_y[0] = 0.0
            self.min_x[1] = self.max_x[1] = self.min_x[2]
            self.min_y[1] = self.max_y[1] = self.min_y[2]
            self.max_x[1] = self.max_x[2] = self.min_x[2]
            self.max_y[1] = self.max_y[2] = self.min_y[2]
            self.min_x[3] = 5.0
            self.max_x[3] = 5.0
            self.min_y[3] = -2.0
            self.max_y[3] = 2.0
        self.entity_ids = [1000 + (p * 7 + 3) % max(1, n) for p in self.payload]


class BvhBuffers:
    def __init__(self, scene, node_cap=None, build_out_cap=None):
        n = scene.n
        self.scene = scene
        self.leaf_min_x = (ctypes.c_float * max(1, n))(*scene.min_x)
        self.leaf_min_y = (ctypes.c_float * max(1, n))(*scene.min_y)
        self.leaf_max_x = (ctypes.c_float * max(1, n))(*scene.max_x)
        self.leaf_max_y = (ctypes.c_float * max(1, n))(*scene.max_y)
        self.leaf_payload_ids = (ctypes.c_uint32 * max(1, n))(*scene.payload)
        self.leaf_layers = (ctypes.c_uint32 * max(1, n))(*scene.layer)
        self.leaf_masks = (ctypes.c_uint32 * max(1, n))(*scene.mask)
        self.leaf_flags = (ctypes.c_uint8 * max(1, n))(*scene.flags)
        self.scratch_indices = (ctypes.c_uint32 * max(1, n))()
        self.scratch_centroids_x = (ctypes.c_float * max(1, n))()
        self.scratch_centroids_y = (ctypes.c_float * max(1, n))()
        max_nodes = max(1, 2 * n - 1)
        if node_cap is None:
            node_cap = max_nodes
        self.node_cap = node_cap
        self.nodes = (BvhNode * max(1, node_cap))()
        for i in range(max(1, node_cap)):
            self.nodes[i].min_x = SENTINEL_F32
        self.out_node_count = ctypes.c_uint32(SENTINEL_U32)
        self.leaf_entity_ids = (ctypes.c_uint32 * max(1, n))(*scene.entity_ids) if n > 0 else (ctypes.c_uint32 * 1)()
        self.cap = max(1, n) if build_out_cap is None else build_out_cap
        self.out_payload = (ctypes.c_uint32 * max(1, self.cap))(*([SENTINEL_U32] * max(1, self.cap)))
        self.out_count = ctypes.c_uint32(SENTINEL_U32)

    def build_args(self):
        return RawBvhBuildArgs(
            leaf_min_x_ptr=ctypes.addressof(self.leaf_min_x),
            leaf_min_y_ptr=ctypes.addressof(self.leaf_min_y),
            leaf_max_x_ptr=ctypes.addressof(self.leaf_max_x),
            leaf_max_y_ptr=ctypes.addressof(self.leaf_max_y),
            leaf_payload_ids_ptr=ctypes.addressof(self.leaf_payload_ids),
            leaf_layers_ptr=ctypes.addressof(self.leaf_layers),
            leaf_masks_ptr=ctypes.addressof(self.leaf_masks),
            leaf_flags_ptr=ctypes.addressof(self.leaf_flags),
            scratch_indices_ptr=ctypes.addressof(self.scratch_indices),
            scratch_centroids_x_ptr=ctypes.addressof(self.scratch_centroids_x),
            scratch_centroids_y_ptr=ctypes.addressof(self.scratch_centroids_y),
            out_nodes_ptr=ctypes.addressof(self.nodes),
            out_node_count_ptr=ctypes.addressof(self.out_node_count),
            leaf_count=self.scene.n,
            node_cap=self.node_cap,
        )

    def validate_tree(self):
        n = self.scene.n
        count = int(self.out_node_count.value)
        if n == 0:
            assert count == 0
            return
        assert count == 2 * n - 1, (count, n)
        seen = set()
        stack = [0]
        while stack:
            idx = stack.pop()
            assert 0 <= idx < count
            node = self.nodes[idx]
            assert node.min_x <= node.max_x
            assert node.min_y <= node.max_y
            if node.tag & TAG_LEAF:
                p = node.right_or_leaf
                assert 0 <= p < n
                assert p not in seen
                seen.add(p)
            else:
                right = node.right_or_leaf
                left = idx + 1
                assert left < count and right < count and right > left
                stack.append(right)
                stack.append(left)
        assert len(seen) == n


def bvh_aabb_overlap(node, qmin_x, qmin_y, qmax_x, qmax_y):
    return (
        node.min_x <= qmax_x and node.max_x >= qmin_x and
        node.min_y <= qmax_y and node.max_y >= qmin_y
    )


def brute_force_query(scene, qmin_x, qmin_y, qmax_x, qmax_y, q_layer, q_mask,
                      q_entity_id, filter_mode, leaf_entity_ids=None):
    out = []
    min_x = scene.min_x
    min_y = scene.min_y
    max_x = scene.max_x
    max_y = scene.max_y
    payload = scene.payload
    layers = scene.layer
    masks = scene.mask
    flags = scene.flags
    for i in range(scene.n):
        if not (min_x[i] <= qmax_x and max_x[i] >= qmin_x and
                min_y[i] <= qmax_y and max_y[i] >= qmin_y):
            continue
        if filter_mode == BVH_FILTER_NONE:
            out.append(payload[i])
        elif filter_mode == BVH_FILTER_HARD_ONLY:
            if flags[i] & 1:
                out.append(payload[i])
        elif filter_mode == BVH_FILTER_SHOULD_COLLIDE:
            if ((q_mask & layers[i]) != 0 or (q_layer & masks[i]) != 0):
                if leaf_entity_ids is not None and q_entity_id != 0:
                    p = payload[i]
                    if leaf_entity_ids[p] == q_entity_id:
                        continue
                out.append(payload[i])
    return out


def make_query_args(buf, qmin_x, qmin_y, qmax_x, qmax_y, q_layer, q_mask,
                    q_entity_id, filter_mode, use_entity_ids=True,
                    out_count_ptr=None, nodes_ptr=None, out_payload_ptr=None):
    return RawBvhQueryArgs(
        nodes_ptr=ctypes.addressof(buf.nodes) if nodes_ptr is None else nodes_ptr,
        leaf_entity_ids_ptr=(ctypes.addressof(buf.leaf_entity_ids) if use_entity_ids else 0),
        out_payload_ids_ptr=ctypes.addressof(buf.out_payload) if out_payload_ptr is None else out_payload_ptr,
        out_count_ptr=ctypes.addressof(buf.out_count) if out_count_ptr is None else out_count_ptr,
        q_min_x=f32(qmin_x), q_min_y=f32(qmin_y), q_max_x=f32(qmax_x), q_max_y=f32(qmax_y),
        q_layer=q_layer, q_mask=q_mask, q_entity_id=q_entity_id,
        filter_mode=filter_mode, node_count=int(buf.out_node_count.value),
        out_cap=buf.cap,
    )


def test_bvh(lib):
    # Empty tree.
    empty_scene = BvhScene(0)
    empty_buf = BvhBuffers(empty_scene, node_cap=1)
    rc = lib.physics_core_bvh_build(ctypes.byref(empty_buf.build_args()))
    assert rc == STATUS_OK
    assert empty_buf.out_node_count.value == 0
    assert lib.physics_core_bvh_build(None) == STATUS_INVALID_ARGS

    # Pirate: a corner hit is inclusive, and either direction of the layer/mask test suffices.
    scene = BvhScene(1)
    scene.min_x = scene.min_y = [-0.0]
    scene.max_x = scene.max_y = [1.0]
    scene.layer, scene.mask = [1 << 31], [2]
    buf = BvhBuffers(scene)
    assert lib.physics_core_bvh_build(ctypes.byref(buf.build_args())) == STATUS_OK
    for x, y in ((0, 0), (0, 1), (1, 0), (1, 1)):
        for layer, mask, hits in ((0, 1 << 31, 1), (2, 0, 1), (1 << 31, 2, 0)):
            args = make_query_args(buf, x, y, x, y, layer, mask, 0, BVH_FILTER_SHOULD_COLLIDE)
            assert lib.physics_core_bvh_query_aabb(ctypes.byref(args)) == STATUS_OK
            assert buf.out_count.value == hits

    # Equal-cost splits keep the earliest boundary. Traversal order also determines
    # which hits a caller receives before reporting the full count on overflow.
    for positions, right, order in (
        ([3, 3], 2, [0, 1]),
        ([2, -2], 2, [1, 0]),
        ([4, 0, 2], 2, [1, 2, 0]),
        ([2, 0, 6, 4], 4, [1, 0, 3, 2]),
    ):
        scene = BvhScene(len(positions))
        scene.min_x = scene.max_x = positions
        scene.min_y = scene.max_y = [0] * scene.n
        buf = BvhBuffers(scene)
        assert lib.physics_core_bvh_build(ctypes.byref(buf.build_args())) == STATUS_OK
        buf.validate_tree()
        assert buf.nodes[0].right_or_leaf == right
        args = make_query_args(buf, -10, -1, 10, 1, 0, 0, 0, BVH_FILTER_NONE)
        args.out_cap = 1
        assert lib.physics_core_bvh_query_aabb(ctypes.byref(args)) == STATUS_OVERFLOW
        assert buf.out_count.value == scene.n
        assert buf.out_payload[:2] == [order[0], SENTINEL_U32]
        args.out_cap = scene.n
        assert lib.physics_core_bvh_query_aabb(ctypes.byref(args)) == STATUS_OK
        assert buf.out_payload[:] == order
    print("BVH split ties, exact traversal order and overflow prefix OK")

    # Single leaf and degenerate AABBs.
    for n in (1, 2, 3, 8, 37):
        scene = BvhScene(n, seed=100 + n)
        buf = BvhBuffers(scene)
        rc = lib.physics_core_bvh_build(ctypes.byref(buf.build_args()))
        assert rc == STATUS_OK, (n, rc)
        buf.validate_tree()
        for _ in range(15):
            rng = random.Random(5000 + n + _)
            x0, y0 = rng.uniform(-80, 80), rng.uniform(-80, 80)
            x1, y1 = x0 + rng.uniform(0, 40), y0 + rng.uniform(0, 40)
            for mode in (0, 1, 2):
                ql = rng.getrandbits(32)
                qm = rng.getrandbits(32)
                qe = rng.choice([0, scene.entity_ids[0] if n else 1])
                args = make_query_args(buf, x0, y0, x1, y1, ql, qm, qe, mode)
                buf.out_count.value = SENTINEL_U32
                rc = lib.physics_core_bvh_query_aabb(ctypes.byref(args))
                ref = sorted(brute_force_query(scene, f32(x0), f32(y0), f32(x1), f32(y1), ql, qm, qe, mode,
                                               list(buf.leaf_entity_ids)))
                got = sorted(int(buf.out_payload[i]) for i in range(min(len(ref), buf.cap)))
                assert rc == (STATUS_OVERFLOW if len(ref) > buf.cap else STATUS_OK), (n, mode, rc, len(ref))
                assert int(buf.out_count.value) == len(ref), (n, mode, buf.out_count.value, len(ref))
                assert got == ref, (n, mode, got[:10], ref[:10])

    # 30,000-leaf station-like brute-force parity across all 3 filter modes.
    scene = BvhScene(30000, seed=20261226, scaled=True)
    buf = BvhBuffers(scene)
    t0 = time.perf_counter()
    rc = lib.physics_core_bvh_build(ctypes.byref(buf.build_args()))
    build_us = (time.perf_counter() - t0) * 1e6
    assert rc == STATUS_OK
    buf.validate_tree()

    rng = random.Random(424242)
    queries = []
    for k in range(60):
        cx = rng.uniform(0, 900)
        cy = rng.uniform(0, 300)
        hw = rng.uniform(0.5, 120)
        hw2 = rng.uniform(0.5, 80)
        queries.append((f32(cx - hw), f32(cy - hw2), f32(cx + hw), f32(cy + hw2)))
    # Explicit boundary/degenerate queries.
    queries += [
        (f32(0.0), f32(0.0), f32(0.0), f32(0.0)),
        (f32(5.0), f32(-2.0), f32(5.0), f32(2.0)),
        (f32(-10000.0), f32(-10000.0), f32(10000.0), f32(10000.0)),
        (f32(9999.0), f32(9999.0), f32(10000.0), f32(10000.0)),
    ]
    for qi, (qx0, qy0, qx1, qy1) in enumerate(queries):
        for mode in (BVH_FILTER_NONE, BVH_FILTER_SHOULD_COLLIDE, BVH_FILTER_HARD_ONLY):
            ql = 0 if qi % 17 == 0 else rng.getrandbits(32)
            qm = 0 if qi % 19 == 0 else rng.getrandbits(32)
            qe = 0 if qi % 11 == 0 else scene.entity_ids[rng.randrange(scene.n)]
            buf.out_count.value = SENTINEL_U32
            args = make_query_args(buf, qx0, qy0, qx1, qy1, ql, qm, qe, mode)
            rc = lib.physics_core_bvh_query_aabb(ctypes.byref(args))
            ref = sorted(brute_force_query(scene, qx0, qy0, qx1, qy1, ql, qm, qe, mode,
                                           list(buf.leaf_entity_ids)))
            assert rc == (STATUS_OVERFLOW if len(ref) > buf.cap else STATUS_OK), (qi, mode, rc, len(ref))
            assert int(buf.out_count.value) == len(ref), (qi, mode, int(buf.out_count.value), len(ref))
            got = sorted(int(buf.out_payload[i]) for i in range(min(len(ref), buf.cap)))
            assert got == ref, (qi, mode, len(got), len(ref), got[:5], ref[:5])

    # Batch query parity on a subset, including query_start/query_end subrange.
    bq_count = 350
    bq = []
    for i in range(bq_count):
        cx = rng.uniform(0, 900)
        cy = rng.uniform(0, 300)
        hw = rng.uniform(0.1, 40)
        hw2 = rng.uniform(0.1, 40)
        bq.append((
            f32(cx - hw), f32(cy - hw2), f32(cx + hw), f32(cy + hw2),
            rng.getrandbits(32), rng.getrandbits(32),
            rng.choice([0, scene.entity_ids[rng.randrange(scene.n)]]),
        ))
    qmin_x = (ctypes.c_float * bq_count)(*[q[0] for q in bq])
    qmin_y = (ctypes.c_float * bq_count)(*[q[1] for q in bq])
    qmax_x = (ctypes.c_float * bq_count)(*[q[2] for q in bq])
    qmax_y = (ctypes.c_float * bq_count)(*[q[3] for q in bq])
    qlayers = (ctypes.c_uint32 * bq_count)(*[q[4] for q in bq])
    qmasks = (ctypes.c_uint32 * bq_count)(*[q[5] for q in bq])
    qentities = (ctypes.c_uint32 * bq_count)(*[q[6] for q in bq])
    out_cap = 200000
    out_qi = (ctypes.c_uint32 * out_cap)(*([SENTINEL_U32] * out_cap))
    out_pid = (ctypes.c_uint32 * out_cap)(*([SENTINEL_U32] * out_cap))
    out_pairs = ctypes.c_uint32(SENTINEL_U32)

    def batch_args(qstart, qend, mode, cap=out_cap, out_qi_ptr=None, out_pid_ptr=None, out_pairs_ptr=None):
        return RawBvhBatchQueryArgs(
            nodes_ptr=ctypes.addressof(buf.nodes),
            leaf_entity_ids_ptr=ctypes.addressof(buf.leaf_entity_ids),
            q_min_x_ptr=ctypes.addressof(qmin_x),
            q_min_y_ptr=ctypes.addressof(qmin_y),
            q_max_x_ptr=ctypes.addressof(qmax_x),
            q_max_y_ptr=ctypes.addressof(qmax_y),
            q_layers_ptr=ctypes.addressof(qlayers),
            q_masks_ptr=ctypes.addressof(qmasks),
            q_entity_ids_ptr=ctypes.addressof(qentities),
            out_query_indices_ptr=ctypes.addressof(out_qi) if out_qi_ptr is None else out_qi_ptr,
            out_payload_ids_ptr=ctypes.addressof(out_pid) if out_pid_ptr is None else out_pid_ptr,
            out_pair_count_ptr=ctypes.addressof(out_pairs) if out_pairs_ptr is None else out_pairs_ptr,
            query_count=bq_count, query_start=qstart, query_end=qend,
            node_count=int(buf.out_node_count.value), filter_mode=mode, out_cap=cap,
        )

    entity_ids_list = list(buf.leaf_entity_ids)
    batch_ref = {}
    for mode in (0, 1, 2):
        for qi in range(bq_count):
            q = bq[qi]
            batch_ref[(mode, qi)] = sorted(
                brute_force_query(scene, q[0], q[1], q[2], q[3], q[4], q[5], q[6], mode, entity_ids_list)
            )
    for mode in (0, 1, 2):
        for qstart, qend in ((0, bq_count), (37, 199)):
            out_qi[:] = [SENTINEL_U32] * out_cap
            out_pid[:] = [SENTINEL_U32] * out_cap
            out_pairs.value = SENTINEL_U32
            rc = lib.physics_core_bvh_query_batch(ctypes.byref(batch_args(qstart, qend, mode)))
            assert rc == STATUS_OK, (mode, qstart, qend, rc)
            total = int(out_pairs.value)
            got = {}
            for k in range(total):
                got.setdefault(int(out_qi[k]), []).append(int(out_pid[k]))
            expected_total = 0
            for qi in range(qstart, qend):
                ref = batch_ref[(mode, qi)]
                expected_total += len(ref)
                assert sorted(got.get(qi, [])) == ref, (mode, qi, len(got.get(qi, [])), len(ref))
            assert total == expected_total, (mode, qstart, qend, total, expected_total)
            if total < out_cap:
                assert out_qi[total] == SENTINEL_U32
                assert out_pid[total] == SENTINEL_U32

    # Batch overflow: cap 17, verify first cap pairs and total count.
    out_qi[:] = [SENTINEL_U32] * out_cap
    out_pid[:] = [SENTINEL_U32] * out_cap
    out_pairs.value = SENTINEL_U32
    rc = lib.physics_core_bvh_query_batch(ctypes.byref(batch_args(0, 40, 0, cap=17)))
    assert rc == STATUS_OVERFLOW, rc
    total = int(out_pairs.value)
    expected = sum(len(batch_ref[(0, qi)]) for qi in range(40))
    assert total == expected and total > 17
    assert all(int(out_pid[i]) != SENTINEL_U32 for i in range(17))
    assert out_pid[17] == SENTINEL_U32 and out_qi[17] == SENTINEL_U32
    pairs = list(zip(out_qi[:17], out_pid[:17]))
    assert len(pairs) == 17

    # Invalid args zero-mutation for query/batch/build.
    def snap_query():
        return (list(buf.out_payload), int(buf.out_count.value))

    snap = snap_query()
    args = make_query_args(buf, 0, 0, 100, 100, 1, 2, 0, 0)
    args.filter_mode = 3
    assert lib.physics_core_bvh_query_aabb(ctypes.byref(args)) == STATUS_INVALID_ARGS
    assert snap_query() == snap
    for ptr_field in ["nodes_ptr", "out_payload_ids_ptr", "out_count_ptr"]:
        a = make_query_args(buf, 0, 0, 100, 100, 1, 2, 0, 0)
        setattr(a, ptr_field, 0)
        assert lib.physics_core_bvh_query_aabb(ctypes.byref(a)) == STATUS_INVALID_ARGS
        assert snap_query() == snap
    assert lib.physics_core_bvh_query_aabb(None) == STATUS_INVALID_ARGS
    assert snap_query() == snap
    # Null leaf_entity_ids is allowed (no self-skip) when q_entity_id != 0.
    a = make_query_args(buf, 0, 0, 100, 100, 1, 2, scene.entity_ids[0], 1, use_entity_ids=False)
    assert lib.physics_core_bvh_query_aabb(ctypes.byref(a)) in (STATUS_OK, STATUS_OVERFLOW)

    snap_b = (list(out_qi[:64]), list(out_pid[:64]), int(out_pairs.value))
    for qstart, qend in ((11, 10), (0, bq_count + 1), (500, 600)):
        out_qi[:] = [SENTINEL_U32] * out_cap
        out_pid[:] = [SENTINEL_U32] * out_cap
        out_pairs.value = SENTINEL_U32
        snap_b = (list(out_qi[:64]), list(out_pid[:64]), int(out_pairs.value))
        a = batch_args(qstart, qend, 0)
        assert lib.physics_core_bvh_query_batch(ctypes.byref(a)) == STATUS_INVALID_ARGS
        assert (list(out_qi[:64]), list(out_pid[:64]), int(out_pairs.value)) == snap_b
    for ptr_field in [
        "nodes_ptr", "q_min_x_ptr", "q_min_y_ptr", "q_max_x_ptr", "q_max_y_ptr",
        "q_layers_ptr", "q_masks_ptr", "q_entity_ids_ptr",
        "out_query_indices_ptr", "out_payload_ids_ptr", "out_pair_count_ptr",
    ]:
        out_qi[:] = [SENTINEL_U32] * out_cap
        out_pid[:] = [SENTINEL_U32] * out_cap
        out_pairs.value = SENTINEL_U32
        snap_b = (list(out_qi[:64]), list(out_pid[:64]), int(out_pairs.value))
        a = batch_args(0, 20, 0)
        setattr(a, ptr_field, 0)
        assert lib.physics_core_bvh_query_batch(ctypes.byref(a)) == STATUS_INVALID_ARGS, ptr_field
        assert (list(out_qi[:64]), list(out_pid[:64]), int(out_pairs.value)) == snap_b
    out_qi[:] = [SENTINEL_U32] * out_cap
    out_pid[:] = [SENTINEL_U32] * out_cap
    out_pairs.value = SENTINEL_U32
    a = batch_args(0, 20, 0)
    a.filter_mode = 9
    assert lib.physics_core_bvh_query_batch(ctypes.byref(a)) == STATUS_INVALID_ARGS
    assert out_pairs.value == SENTINEL_U32

    # Build invalid args zero-mutation.
    bbuf = BvhBuffers(BvhScene(16, seed=77))
    before_nodes = bytes(bbuf.nodes)
    b0 = bbuf.build_args()
    b0.node_cap = 10  # needs 31
    assert lib.physics_core_bvh_build(ctypes.byref(b0)) == STATUS_INVALID_ARGS
    assert bytes(bbuf.nodes) == before_nodes and bbuf.out_node_count.value == SENTINEL_U32
    for ptr_field in [
        "leaf_min_x_ptr", "leaf_min_y_ptr", "leaf_max_x_ptr", "leaf_max_y_ptr",
        "leaf_payload_ids_ptr", "leaf_layers_ptr", "leaf_masks_ptr", "leaf_flags_ptr",
        "scratch_indices_ptr", "scratch_centroids_x_ptr", "scratch_centroids_y_ptr",
        "out_nodes_ptr", "out_node_count_ptr",
    ]:
        a = bbuf.build_args()
        setattr(a, ptr_field, 0)
        assert lib.physics_core_bvh_build(ctypes.byref(a)) == STATUS_INVALID_ARGS, ptr_field
        assert bytes(bbuf.nodes) == before_nodes and bbuf.out_node_count.value == SENTINEL_U32

    # BVH concurrency: 8 threads x 200 batch iterations over read-only tree/queries.
    errors = []
    barrier = threading.Barrier(8)

    def bvh_worker(tid):
        try:
            qi_buf = (ctypes.c_uint32 * 4096)()
            pid_buf = (ctypes.c_uint32 * 4096)()
            pairs = ctypes.c_uint32(0)
            for it in range(200):
                mode = (tid + it) % 3
                start = (tid * 17 + it * 3) % 200
                end = start + 100
                a = batch_args(start, end, mode, cap=4096,
                               out_qi_ptr=ctypes.addressof(qi_buf),
                               out_pid_ptr=ctypes.addressof(pid_buf),
                               out_pairs_ptr=ctypes.addressof(pairs))
                rc = lib.physics_core_bvh_query_batch(ctypes.byref(a))
                assert rc in (STATUS_OK, STATUS_OVERFLOW)
                total = int(pairs.value)
                assert total <= 4096 or rc == STATUS_OVERFLOW
                # Verify first pair corresponds to a query in range and payload in scene.
                if total > 0:
                    assert start <= int(qi_buf[0]) < end
                    assert 0 <= int(pid_buf[0]) < scene.n
                if it == 0:
                    barrier.wait()
        except Exception as exc:
            errors.append((tid, repr(exc)))

    threads = [threading.Thread(target=bvh_worker, args=(i,)) for i in range(8)]
    for t in threads:
        t.start()
    for t in threads:
        t.join()
    assert not errors, errors[:4]

    # Microbenchmarks (best of 5 for build/single/batch).
    build_times = []
    for _ in range(5):
        s = BvhScene(30000, seed=20261226, scaled=True)
        b = BvhBuffers(s)
        t0 = time.perf_counter()
        rc = lib.physics_core_bvh_build(ctypes.byref(b.build_args()))
        build_times.append((time.perf_counter() - t0) * 1e6)
        assert rc == STATUS_OK
    build_us = min(build_times)

    single_times = []
    for _ in range(5):
        t0 = time.perf_counter()
        iters = 4000
        for k in range(iters):
            q = queries[k % len(queries)]
            buf.out_count.value = 0
            a = make_query_args(buf, q[0], q[1], q[2], q[3], 0xFFFFFFFF, 0xFFFFFFFF, 0, 0)
            lib.physics_core_bvh_query_aabb(ctypes.byref(a))
        single_times.append((time.perf_counter() - t0) * 1e6 / iters)
    single_us = min(single_times)

    def bench_batch(nthreads):
        reps = 20

        def run_once():
            start_event = threading.Event()
            errors = []
            pair_counts = [0] * nthreads

            def worker(tid):
                try:
                    per = (350 + nthreads - 1) // nthreads
                    qstart = tid * per
                    qend = min(350, qstart + per)
                    if qstart >= qend:
                        qstart, qend = 0, 1
                    cap = out_cap
                    qi_local = (ctypes.c_uint32 * cap)()
                    pid_local = (ctypes.c_uint32 * cap)()
                    pairs = ctypes.c_uint32(0)
                    a = batch_args(qstart, qend, 0, cap=cap,
                                   out_qi_ptr=ctypes.addressof(qi_local),
                                   out_pid_ptr=ctypes.addressof(pid_local),
                                   out_pairs_ptr=ctypes.addressof(pairs))
                    start_event.wait()
                    for _ in range(reps):
                        pairs.value = 0
                        rc = lib.physics_core_bvh_query_batch(ctypes.byref(a))
                        assert rc == STATUS_OK
                        pair_counts[tid] = int(pairs.value)
                except Exception as exc:
                    errors.append((tid, repr(exc)))

            tls = [threading.Thread(target=worker, args=(tid,)) for tid in range(nthreads)]
            for t in tls:
                t.start()
            # Make sure every worker is blocked on the event before timing starts.
            time.sleep(0.002)
            tstart = time.perf_counter()
            start_event.set()
            for t in tls:
                t.join()
            elapsed = time.perf_counter() - tstart
            assert not errors, errors
            return elapsed * 1e6 / reps

        return min(run_once() for _ in range(5))

    batch_1t = bench_batch(1)
    batch_6t = bench_batch(6)
    print(f"[bench] BVH 30k build: {build_us:.1f} us")
    print(f"[bench] BVH single query: {single_us:.3f} us/q")
    print(f"[bench] BVH 350-query batch: 1t={batch_1t:.1f} us, 6t={batch_6t:.1f} us")

    return {
        "build_us": build_us,
        "single_us": single_us,
        "batch_1t_us": batch_1t,
        "batch_6t_us": batch_6t,
    }



# ---------------------------------------------------------------------------
# Island solver reference, harness and tests
# ---------------------------------------------------------------------------

def va(a,b): return (F_add(a[0], b[0]), F_add(a[1], b[1]))
def vs(a,b): return (F_sub(a[0], b[0]), F_sub(a[1], b[1]))
def vm(a,s): return (F_mul(a[0], s), F_mul(a[1], s))
def vneg(a): return (F_sub(0.0, a[0]), F_sub(0.0, a[1]))
def vdot(a,b): return F_add(F_mul(a[0], b[0]), F_mul(a[1], b[1]))
def cross_vv(a,b): return F_sub(F_mul(a[0], b[1]), F_mul(a[1], b[0]))
def cross_sv(s,a): return (F_mul(F_sub(0.0, s), a[1]), F_mul(s, a[0]))
def cross_vs(a,s): return (F_mul(s, a[1]), F_mul(F_sub(0.0, s), a[0]))
def rotate(c,s,v): return (F_sub(F_mul(c, v[0]), F_mul(s, v[1])), F_add(F_mul(s, v[0]), F_mul(c, v[1])))
def xf_mul(xf, v):
    c, s, px, py = xf
    return (F_add(F_sub(F_mul(c, v[0]), F_mul(s, v[1])), px),
            F_add(F_add(F_mul(s, v[0]), F_mul(c, v[1])), py))
def mat_mul(mx,my,mz,mw,v):
    return (F_add(F_mul(mx, v[0]), F_mul(my, v[1])),
            F_add(F_mul(mz, v[0]), F_mul(mw, v[1])))
def close_to_percent(a, b):
    eps = max(max(abs(a), abs(b)) * 0.00001, 0.00001)
    return abs(F_abs(F_sub(a, b))) <= eps

def initialize_manifold(mtype, point_count, xf_a, xf_b, ra, rb, lnormal, lpoint, lp0, lp1):
    normal = (0.0, 0.0)
    p0 = (0.0, 0.0)
    p1 = (0.0, 0.0)
    if point_count == 0:
        return normal, p0, p1
    if mtype == MANIFOLD_CIRCLES:
        normal = (1.0, 0.0)
        pa = xf_mul(xf_a, lpoint)
        pb = xf_mul(xf_b, lp0)
        diff = vs(pb, pa)
        lensq = F_add(F_mul(diff[0], diff[0]), F_mul(diff[1], diff[1]))
        if lensq > 0.0:
            length = F_sqrt(lensq)
            normal = (F_div(diff[0], length), F_div(diff[1], length))
        ca = va(pa, vm(normal, ra))
        cb = vs(pb, vm(normal, rb))
        p0 = vm(va(ca, cb), f32(0.5))
    elif mtype == MANIFOLD_FACE_A:
        normal = rotate(xf_a[0], xf_a[1], lnormal)
        plane = xf_mul(xf_a, lpoint)
        clip0 = xf_mul(xf_b, lp0)
        ca0 = va(clip0, vm(normal, F_sub(ra, vdot(vs(clip0, plane), normal))))
        cb0 = vs(clip0, vm(normal, rb))
        p0 = vm(va(ca0, cb0), f32(0.5))
        if point_count >= 2:
            clip1 = xf_mul(xf_b, lp1)
            ca1 = va(clip1, vm(normal, F_sub(ra, vdot(vs(clip1, plane), normal))))
            cb1 = vs(clip1, vm(normal, rb))
            p1 = vm(va(ca1, cb1), f32(0.5))
    elif mtype == MANIFOLD_FACE_B:
        normal = rotate(xf_b[0], xf_b[1], lnormal)
        plane = xf_mul(xf_b, lpoint)
        clip0 = xf_mul(xf_a, lp0)
        cb0 = va(clip0, vm(normal, F_sub(rb, vdot(vs(clip0, plane), normal))))
        ca0 = vs(clip0, vm(normal, ra))
        p0 = vm(va(ca0, cb0), f32(0.5))
        if point_count >= 2:
            clip1 = xf_mul(xf_a, lp1)
            cb1 = va(clip1, vm(normal, F_sub(rb, vdot(vs(clip1, plane), normal))))
            ca1 = vs(clip1, vm(normal, ra))
            p1 = vm(va(ca1, cb1), f32(0.5))
        normal = vneg(normal)
    return normal, p0, p1

def position_manifold(mtype, index, xf_a, xf_b, ra, rb, lnormal, lpoint, lp0, lp1):
    normal = (0.0, 0.0); point = (0.0, 0.0); sep = 0.0
    if mtype == MANIFOLD_CIRCLES:
        pa = xf_mul(xf_a, lpoint)
        pb = xf_mul(xf_b, lp0)
        diff = vs(pb, pa)
        normal = diff
        if normal[0] != 0.0 or normal[1] != 0.0:
            length = F_sqrt(F_add(F_mul(normal[0], normal[0]), F_mul(normal[1], normal[1])))
            normal = (F_div(normal[0], length), F_div(normal[1], length))
        point = vm(va(pa, pb), f32(0.5))
        sep = F_sub(F_sub(vdot(diff, normal), ra), rb)
    elif mtype == MANIFOLD_FACE_A:
        normal = rotate(xf_a[0], xf_a[1], lnormal)
        plane = xf_mul(xf_a, lpoint)
        clip = xf_mul(xf_b, lp0 if index == 0 else lp1)
        sep = F_sub(F_sub(vdot(vs(clip, plane), normal), ra), rb)
        point = clip
    elif mtype == MANIFOLD_FACE_B:
        normal = rotate(xf_b[0], xf_b[1], lnormal)
        plane = xf_mul(xf_b, lpoint)
        clip = xf_mul(xf_a, lp0 if index == 0 else lp1)
        sep = F_sub(F_sub(vdot(vs(clip, plane), normal), ra), rb)
        point = clip
        normal = vneg(normal)
    return normal, point, sep

def ref_solve(w, isl_start, isl_end, trace=None):
    # deep copy mutable lists
    d = copy.deepcopy(w)
    bt = d['body_type']; bf = d['body_flags']
    p_x = d['body_pos_x']; p_y = d['body_pos_y']; ang = d['body_angle']
    lvx = d['body_lin_vel_x']; lvy = d['body_lin_vel_y']; av = d['body_ang_vel']
    lcx = d['body_local_center_x']; lcy = d['body_local_center_y']
    fx = d['body_force_x']; fy = d['body_force_y']; torque = d['body_torque']
    invm = d['body_inv_mass']; invi = d['body_inv_i']
    lind = d['body_lin_damp']; angd = d['body_ang_damp']
    st = d['body_sleep_time']
    out_sleep = [0] * len(p_x)
    out_pos_solved = [0] * len(d['island_body_offsets'])

    cfg = d['cfg']
    ft = cfg['frame_time']
    sleep_active = cfg['sleep_allowed'] != 0 and cfg['prediction'] == 0

    for isl in range(isl_start, isl_end):
        bo = d['island_body_offsets'][isl]
        bc = d['island_body_counts'][isl]
        co = d['island_contact_offsets'][isl]
        cc = d['island_contact_counts'][isl]
        flags = d['island_flags'][isl]
        # stage1
        for bi in range(bc):
            g = bo + bi
            out_sleep[g] = 0
            btype = bt[g]
            olvx, olvy, oav = lvx[g], lvy[g], av[g]
            if sleep_active and btype != BODY_TYPE_STATIC:
                allowed = (bf[g] & BODY_FLAG_SLEEPING_ALLOWED) != 0
                ang_sq = F_mul(oav, oav)
                lin_sq = F_add(F_mul(olvx, olvx), F_mul(olvy, olvy))
                must_reset = (not allowed) or ang_sq > cfg['angular_tol_sqr'] or lin_sq > cfg['linear_tol_sqr']
                out_sleep[g] = 1 if must_reset else 0
            if btype == BODY_TYPE_DYNAMIC:
                im = invm[g]
                if (bf[g] & BODY_FLAG_IGNORE_GRAVITY) != 0:
                    nlvx = F_add(olvx, F_mul(F_mul(fx[g], ft), im))
                    nlvy = F_add(olvy, F_mul(F_mul(fy[g], ft), im))
                else:
                    nlvx = F_add(olvx, F_mul(F_add(cfg['gravity_x'], F_mul(fx[g], im)), ft))
                    nlvy = F_add(olvy, F_mul(F_add(cfg['gravity_y'], F_mul(fy[g], im)), ft))
                nav = F_add(oav, F_mul(F_mul(invi[g], torque[g]), ft))
                lfac = F_clamp(F_sub(1.0, F_mul(ft, lind[g])), 0.0, 1.0)
                afac = F_clamp(F_sub(1.0, F_mul(ft, angd[g])), 0.0, 1.0)
                lvx[g] = F_mul(nlvx, lfac); lvy[g] = F_mul(nlvy, lfac); av[g] = F_mul(nav, afac)
        if cc > 0:
            scratch = []
            cidx_a = d['c_index_a']; cidx_b = d['c_index_b']
            cima = d['c_inv_mass_a']; cimb = d['c_inv_mass_b']
            ciia = d['c_inv_i_a']; ciib = d['c_inv_i_b']
            fric = d['c_friction']; rest = d['c_restitution']; tspeed = d['c_tangent_speed']
            ra = d['c_radius_a']; rb = d['c_radius_b']
            lnx = d['c_local_normal_x']; lny = d['c_local_normal_y']
            lpx = d['c_local_point_x']; lpy = d['c_local_point_y']
            p0lx = d['c_point0_local_x']; p0ly = d['c_point0_local_y']
            p1lx = d['c_point1_local_x']; p1ly = d['c_point1_local_y']
            p0ni = d['c_point0_normal_impulse']; p0ti = d['c_point0_tangent_impulse']
            p1ni = d['c_point1_normal_impulse']; p1ti = d['c_point1_tangent_impulse']
            ctype = d['c_manifold_type']; cpc = d['c_point_count']
            for ci in range(cc):
                cg = co + ci
                ia, ib = cidx_a[cg], cidx_b[cg]
                ima, imb = cima[cg], cimb[cg]
                iia, iib = ciia[cg], ciib[cg]
                pc = cpc[cg]; mtype = ctype[cg]
                sc = {
                    'normal': (0.0, 0.0), 'friction': fric[cg], 'tangent_speed': tspeed[cg],
                    'inv_mass_a': ima, 'inv_mass_b': imb, 'inv_i_a': iia, 'inv_i_b': iib,
                    'index_a': ia, 'index_b': ib, 'eff': pc,
                    'p0_rel_a': (0.0,0.0), 'p0_rel_b': (0.0,0.0), 'p0_nmass': 0.0, 'p0_tmass': 0.0,
                    'p0_bias': 0.0, 'p0_ni': 0.0, 'p0_ti': 0.0,
                    'p1_rel_a': (0.0,0.0), 'p1_rel_b': (0.0,0.0), 'p1_nmass': 0.0, 'p1_tmass': 0.0,
                    'p1_bias': 0.0, 'p1_ni': 0.0, 'p1_ti': 0.0,
                    'k': (0.0,0.0,0.0,0.0), 'normal_mass': (0.0,0.0,0.0,0.0),
                }
                if cfg['warm_starting'] != 0:
                    sc['p0_ni'] = F_mul(cfg['dt_ratio'], p0ni[cg])
                    sc['p0_ti'] = F_mul(cfg['dt_ratio'], p0ti[cg])
                    if pc == 2:
                        sc['p1_ni'] = F_mul(cfg['dt_ratio'], p1ni[cg])
                        sc['p1_ti'] = F_mul(cfg['dt_ratio'], p1ti[cg])
                ga = bo + ia; gb = bo + ib
                ca = (p_x[ga], p_y[ga]); cb = (p_x[gb], p_y[gb])
                aa, ab = ang[ga], ang[gb]
                la = (lvx[ga], lvy[ga]); lb = (lvx[gb], lvy[gb])
                waa, wab = av[ga], av[gb]
                lca = (lcx[ga], lcy[ga]); lcb = (lcx[gb], lcy[gb])
                qac, qas = F_cos(aa), F_sin(aa)
                rota = rotate(qac, qas, lca)
                xfa = (qac, qas, F_sub(ca[0], rota[0]), F_sub(ca[1], rota[1]))
                qbc, qbs = F_cos(ab), F_sin(ab)
                rotb = rotate(qbc, qbs, lcb)
                xfb = (qbc, qbs, F_sub(cb[0], rotb[0]), F_sub(cb[1], rotb[1]))
                normal, p0, p1 = initialize_manifold(
                    mtype, pc, xfa, xfb, ra[cg], rb[cg],
                    (lnx[cg], lny[cg]), (lpx[cg], lpy[cg]),
                    (p0lx[cg], p0ly[cg]), (p1lx[cg], p1ly[cg]),
                )
                sc['normal'] = normal
                tangent = cross_vs(normal, 1.0)
                def point_constraints(pt):
                    rela = vs(pt, ca); relb = vs(pt, cb)
                    rna = cross_vv(rela, normal); rnb = cross_vv(relb, normal)
                    kn = F_add(F_add(F_add(ima, imb), F_mul(F_mul(iia, rna), rna)), F_mul(F_mul(iib, rnb), rnb))
                    nmass = F_div(1.0, kn) if kn > 0.0 else 0.0
                    rta = cross_vv(rela, tangent); rtb = cross_vv(relb, tangent)
                    kt = F_add(F_add(F_add(ima, imb), F_mul(F_mul(iia, rta), rta)), F_mul(F_mul(iib, rtb), rtb))
                    tmass = F_div(1.0, kt) if kt > 0.0 else 0.0
                    dvtail = vs(vs(va(lb, cross_sv(wab, relb)), la), cross_sv(waa, rela))
                    vrel = vdot(normal, dvtail)
                    bias = 0.0
                    if vrel < F_sub(0.0, cfg['velocity_threshold']):
                        bias = F_mul(F_sub(0.0, rest[cg]), vrel)
                    return rela, relb, rna, rnb, nmass, tmass, bias
                p0_rel_a, p0_rel_b, rn0a, rn0b, nm0, tm0, bias0 = point_constraints(p0)
                sc['p0_rel_a'] = p0_rel_a; sc['p0_rel_b'] = p0_rel_b
                sc['p0_nmass'] = nm0; sc['p0_tmass'] = tm0; sc['p0_bias'] = bias0
                if pc == 2:
                    p1_rel_a, p1_rel_b, rn1a, rn1b, nm1, tm1, bias1 = point_constraints(p1)
                    sc['p1_rel_a'] = p1_rel_a; sc['p1_rel_b'] = p1_rel_b
                    sc['p1_nmass'] = nm1; sc['p1_tmass'] = tm1; sc['p1_bias'] = bias1
                    k11 = F_add(F_add(F_add(ima, imb), F_mul(F_mul(iia, rn0a), rn0a)), F_mul(F_mul(iib, rn0b), rn0b))
                    k22 = F_add(F_add(F_add(ima, imb), F_mul(F_mul(iia, rn1a), rn1a)), F_mul(F_mul(iib, rn1b), rn1b))
                    k12 = F_add(F_add(F_add(ima, imb), F_mul(F_mul(iia, rn0a), rn1a)), F_mul(F_mul(iib, rn0b), rn1b))
                    det0 = F_sub(F_mul(k11, k22), F_mul(k12, k12))
                    if F_mul(k11, k11) < F_mul(K_MAX_CONDITION_NUMBER, det0):
                        sc['k'] = (k11, k12, k12, k22)
                        det = F_div(1.0, det0) if det0 != 0.0 else det0
                        sc['normal_mass'] = (F_mul(det, k22), F_mul(F_sub(0.0, det), k12), F_mul(F_sub(0.0, det), k12), F_mul(det, k11))
                    else:
                        sc['eff'] = 1
                        if trace is not None: trace.append(('illcond', isl, ci))
                scratch.append(sc)
            if cfg['warm_starting'] != 0:
                for ci in range(cc):
                    sc = scratch[ci]
                    ga = bo + sc['index_a']; gb = bo + sc['index_b']
                    v_a = (lvx[ga], lvy[ga]); w_a = av[ga]
                    v_b = (lvx[gb], lvy[gb]); w_b = av[gb]
                    normal = sc['normal']; tangent = cross_vs(normal, 1.0)
                    for j in range(sc['eff']):
                        if j == 0:
                            rela, relb = sc['p0_rel_a'], sc['p0_rel_b']
                            ni, ti = sc['p0_ni'], sc['p0_ti']
                        else:
                            rela, relb = sc['p1_rel_a'], sc['p1_rel_b']
                            ni, ti = sc['p1_ni'], sc['p1_ti']
                        p = va(vm(normal, ni), vm(tangent, ti))
                        w_a = F_sub(w_a, F_mul(sc['inv_i_a'], cross_vv(rela, p)))
                        v_a = vs(v_a, vm(p, sc['inv_mass_a']))
                        w_b = F_add(w_b, F_mul(sc['inv_i_b'], cross_vv(relb, p)))
                        v_b = va(v_b, vm(p, sc['inv_mass_b']))
                    lvx[ga], lvy[ga], av[ga] = v_a[0], v_a[1], w_a
                    lvx[gb], lvy[gb], av[gb] = v_b[0], v_b[1], w_b
            for vi in range(cfg['velocity_iterations']):
                for ci in range(cc):
                    sc = scratch[ci]
                    ga = bo + sc['index_a']; gb = bo + sc['index_b']
                    v_a = (lvx[ga], lvy[ga]); w_a = av[ga]
                    v_b = (lvx[gb], lvy[gb]); w_b = av[gb]
                    ma, ia, mb, ib = sc['inv_mass_a'], sc['inv_i_a'], sc['inv_mass_b'], sc['inv_i_b']
                    normal = sc['normal']; tangent = cross_vs(normal, 1.0)
                    friction = sc['friction']; tspeed = sc['tangent_speed']
                    eff = sc['eff']
                    # tangent points
                    for j in range(eff):
                        if j == 0:
                            rela, relb = sc['p0_rel_a'], sc['p0_rel_b']
                            ni = sc['p0_ni']; tmass = sc['p0_tmass']; ti = sc['p0_ti']
                        else:
                            rela, relb = sc['p1_rel_a'], sc['p1_rel_b']
                            ni = sc['p1_ni']; tmass = sc['p1_tmass']; ti = sc['p1_ti']
                        dv = vs(vs(va(v_b, cross_sv(w_b, relb)), v_a), cross_sv(w_a, rela))
                        vt = F_sub(vdot(dv, tangent), tspeed)
                        lambda0 = F_mul(tmass, F_sub(0.0, vt))
                        maxf = F_mul(friction, ni)
                        new_imp = F_clamp(F_add(ti, lambda0), F_sub(0.0, maxf), maxf)
                        lam = F_sub(new_imp, ti)
                        p = vm(tangent, lam)
                        v_a = vs(v_a, vm(p, ma))
                        w_a = F_sub(w_a, F_mul(ia, cross_vv(rela, p)))
                        v_b = va(v_b, vm(p, mb))
                        w_b = F_add(w_b, F_mul(ib, cross_vv(relb, p)))
                        if j == 0: sc['p0_ti'] = new_imp
                        else: sc['p1_ti'] = new_imp
                    if eff == 1:
                        rela, relb = sc['p0_rel_a'], sc['p0_rel_b']
                        dv = vs(vs(va(v_b, cross_sv(w_b, relb)), v_a), cross_sv(w_a, rela))
                        vn = vdot(dv, normal)
                        lam0 = F_mul(F_sub(0.0, sc['p0_nmass']), F_sub(vn, sc['p0_bias']))
                        cand = F_add(sc['p0_ni'], lam0)
                        new_imp = cand if cand > 0.0 else 0.0
                        lam = F_sub(new_imp, sc['p0_ni'])
                        p = vm(normal, lam)
                        v_a = vs(v_a, vm(p, ma)); w_a = F_sub(w_a, F_mul(ia, cross_vv(rela, p)))
                        v_b = va(v_b, vm(p, mb)); w_b = F_add(w_b, F_mul(ib, cross_vv(relb, p)))
                        sc['p0_ni'] = new_imp
                    else:
                        rela0, relb0 = sc['p0_rel_a'], sc['p0_rel_b']
                        rela1, relb1 = sc['p1_rel_a'], sc['p1_rel_b']
                        a0 = (sc['p0_ni'], sc['p1_ni'])
                        dv1 = vs(vs(va(v_b, cross_sv(w_b, relb0)), v_a), cross_sv(w_a, rela0))
                        dv2 = vs(vs(va(v_b, cross_sv(w_b, relb1)), v_a), cross_sv(w_a, rela1))
                        vn1 = vdot(dv1, normal); vn2 = vdot(dv2, normal)
                        bv = (F_sub(vn1, sc['p0_bias']), F_sub(vn2, sc['p1_bias']))
                        ka = mat_mul(*sc['k'], a0)
                        bv = vs(bv, ka)
                        xcase = None
                        case = 0
                        x1 = vneg(mat_mul(*sc['normal_mass'], bv))
                        if x1[0] >= 0.0 and x1[1] >= 0.0:
                            xcase = x1; case = 1
                        else:
                            x2x = F_mul(F_sub(0.0, sc['p0_nmass']), bv[0])
                            x2y = 0.0
                            vn2c = F_add(F_mul(sc['k'][1], x2x), bv[1])
                            if x2x >= 0.0 and vn2c >= 0.0:
                                xcase = (x2x, x2y); case = 2
                            else:
                                x3x = 0.0; x3y = F_mul(F_sub(0.0, sc['p1_nmass']), bv[1])
                                vn1c = F_add(F_mul(sc['k'][2], x3y), bv[0])
                                if x3y >= 0.0 and vn1c >= 0.0:
                                    xcase = (x3x, x3y); case = 3
                                else:
                                    if bv[0] >= 0.0 and bv[1] >= 0.0:
                                        xcase = (0.0, 0.0); case = 4
                        if trace is not None and case != 0:
                            trace.append(('case', isl, ci, case))
                        if xcase is not None:
                            dvec = vs(xcase, a0)
                            p1 = vm(normal, dvec[0]); p2 = vm(normal, dvec[1])
                            v_a = vs(v_a, vm(va(p1, p2), ma))
                            w_a = F_sub(w_a, F_mul(ia, F_add(cross_vv(rela0, p1), cross_vv(rela1, p2))))
                            v_b = va(v_b, vm(va(p1, p2), mb))
                            w_b = F_add(w_b, F_mul(ib, F_add(cross_vv(relb0, p1), cross_vv(relb1, p2))))
                            sc['p0_ni'] = xcase[0]; sc['p1_ni'] = xcase[1]
                    lvx[ga], lvy[ga], av[ga] = v_a[0], v_a[1], w_a
                    lvx[gb], lvy[gb], av[gb] = v_b[0], v_b[1], w_b
            for ci in range(cc):
                sc = scratch[ci]; cg = co + ci
                if sc['eff'] >= 1:
                    p0ni[cg] = sc['p0_ni']; p0ti[cg] = sc['p0_ti']
                if sc['eff'] >= 2:
                    p1ni[cg] = sc['p1_ni']; p1ti[cg] = sc['p1_ti']
        # integrate
        max_vel = F_div(cfg['max_translation'], ft)
        max_vel_sq = F_mul(max_vel, max_vel)
        max_ang = F_div(cfg['max_rotation'], ft)
        max_ang_sq = F_mul(max_ang, max_ang)
        for bi in range(bc):
            g = bo + bi
            if bt[g] != BODY_TYPE_STATIC:
                lv = (lvx[g], lvy[g]); w = av[g]
                vel_sq = F_add(F_mul(lv[0], lv[0]), F_mul(lv[1], lv[1]))
                if vel_sq > max_vel_sq:
                    fac = F_div(max_vel, F_sqrt(vel_sq))
                    lv = (F_mul(lv[0], fac), F_mul(lv[1], fac))
                if F_mul(w, w) > max_ang_sq:
                    w = F_mul(w, F_div(max_ang, F_abs(w)))
                lvx[g], lvy[g], av[g] = lv[0], lv[1], w
                p_x[g] = F_add(p_x[g], F_mul(lv[0], ft))
                p_y[g] = F_add(p_y[g], F_mul(lv[1], ft))
                ang[g] = F_add(ang[g], F_mul(w, ft))
        # position constraints
        pos_solved = False
        if cc > 0:
            for it in range(cfg['position_iterations']):
                min_sep = 0.0
                for ci in range(cc):
                    cg = co + ci
                    ia, ib = cidx_a[cg], cidx_b[cg]
                    ga, gb = bo + ia, bo + ib
                    lca = (lcx[ga], lcy[ga]); lcb = (lcx[gb], lcy[gb])
                    ma, ia_i, mb, ib_i = cima[cg], ciia[cg], cimb[cg], ciib[cg]
                    pc = cpc[cg]; mtype = ctype[cg]
                    ca_x, ca_y, aa = p_x[ga], p_y[ga], ang[ga]
                    cb_x, cb_y, ab = p_x[gb], p_y[gb], ang[gb]
                    ln = (lnx[cg], lny[cg]); lp = (lpx[cg], lpy[cg])
                    lp0 = (p0lx[cg], p0ly[cg]); lp1 = (p1lx[cg], p1ly[cg])
                    for j in range(pc):
                        qac, qas = F_cos(aa), F_sin(aa)
                        rota = rotate(qac, qas, lca)
                        xfa = (qac, qas, F_sub(ca_x, rota[0]), F_sub(ca_y, rota[1]))
                        qbc, qbs = F_cos(ab), F_sin(ab)
                        rotb = rotate(qbc, qbs, lcb)
                        xfb = (qbc, qbs, F_sub(cb_x, rotb[0]), F_sub(cb_y, rotb[1]))
                        normal, point, sep = position_manifold(mtype, j, xfa, xfb, ra[cg], rb[cg], ln, lp, lp0, lp1)
                        r_a = vs(point, (ca_x, ca_y)); r_b = vs(point, (cb_x, cb_y))
                        min_sep = F_min(min_sep, sep)
                        cval = F_clamp(F_mul(cfg['baumgarte'], F_add(sep, cfg['linear_slop'])),
                                       F_sub(0.0, cfg['max_linear_correction']), 0.0)
                        rna = cross_vv(r_a, normal); rnb = cross_vv(r_b, normal)
                        kval = F_add(F_add(F_add(ma, mb), F_mul(F_mul(ia_i, rna), rna)), F_mul(F_mul(ib_i, rnb), rnb))
                        imp = F_div(F_sub(0.0, cval), kval) if kval > 0.0 else 0.0
                        p = vm(normal, imp)
                        ca_x = F_sub(ca_x, F_mul(p[0], ma))
                        ca_y = F_sub(ca_y, F_mul(p[1], ma))
                        aa = F_sub(aa, F_mul(ia_i, cross_vv(r_a, p)))
                        cb_x = F_add(cb_x, F_mul(p[0], mb))
                        cb_y = F_add(cb_y, F_mul(p[1], mb))
                        ab = F_add(ab, F_mul(ib_i, cross_vv(r_b, p)))
                    p_x[ga], p_y[ga], ang[ga] = ca_x, ca_y, aa
                    p_x[gb], p_y[gb], ang[gb] = cb_x, cb_y, ab
                if min_sep >= F_sub(0.0, F_mul(3.0, cfg['linear_slop'])):
                    pos_solved = True
                    break
        elif cfg['position_iterations'] > 0:
            pos_solved = True
        out_pos_solved[isl] = 1 if pos_solved else 0
        # finalise
        if cfg['do_finalise'] != 0:
            for bi in range(bc):
                g = bo + bi
                if bt[g] != BODY_TYPE_STATIC and d['body_has_parent'][g] != 0:
                    world_rot = f32(float(d['body_parent_rot'][g]) + float(d['body_orig_local_rot'][g]))
                    angle = ang[g]
                    qc, qs = F_cos(angle), F_sin(angle)
                    lc = (lcx[g], lcy[g])
                    rlc = rotate(qc, qs, lc)
                    adjusted = vs((p_x[g], p_y[g]), rlc)
                    m11 = d['body_parent_inv_m11'][g]; m12 = d['body_parent_inv_m12'][g]
                    m21 = d['body_parent_inv_m21'][g]; m22 = d['body_parent_inv_m22'][g]
                    m31 = d['body_parent_inv_m31'][g]; m32 = d['body_parent_inv_m32'][g]
                    sx = F_add(F_add(F_mul(adjusted[0], m11), F_mul(adjusted[1], m21)), m31)
                    sy = F_add(F_add(F_mul(adjusted[0], m12), F_mul(adjusted[1], m22)), m32)
                    d['out_solved_pos_x'][g] = F_sub(sx, d['body_orig_local_pos_x'][g])
                    d['out_solved_pos_y'][g] = F_sub(sy, d['body_orig_local_pos_y'][g])
                    d['out_solved_angle'][g] = F_sub(angle, world_rot)
        # sleep
        if sleep_active:
            def set_st(g, val):
                if not close_to_percent(val, st[g]):
                    st[g] = val
            if flags & ISLAND_LONE:
                for bi in range(bc):
                    g = bo + bi
                    if bt[g] != BODY_TYPE_STATIC:
                        pred = out_sleep[g] != 0
                        old = st[g]
                        if pred:
                            set_st(g, 0.0)
                        else:
                            set_st(g, F_add(old, ft))
                        now = st[g]
                        out_sleep[g] = 1 if (now >= cfg['time_to_sleep'] and pos_solved) else 0
            else:
                min_sleep = float(f32(3.4028234663852886e+38))
                for bi in range(bc):
                    g = bo + bi
                    if bt[g] != BODY_TYPE_STATIC:
                        pred = out_sleep[g] != 0
                        old = st[g]
                        if pred:
                            set_st(g, 0.0)
                            min_sleep = 0.0
                        else:
                            set_st(g, F_add(old, ft))
                            min_sleep = F_min(min_sleep, st[g])
                if min_sleep >= cfg['time_to_sleep'] and pos_solved:
                    for bi in range(bc):
                        out_sleep[bo + bi] = 1
                else:
                    for bi in range(bc):
                        out_sleep[bo + bi] = 0
    d['out_sleep_status'] = out_sleep
    d['out_island_pos_solved'] = out_pos_solved
    # sync body arrays aliases
    d['body_pos_x'] = p_x; d['body_pos_y'] = p_y; d['body_angle'] = ang
    d['body_lin_vel_x'] = lvx; d['body_lin_vel_y'] = lvy; d['body_ang_vel'] = av
    d['body_sleep_time'] = st
    return d


DEFAULT_CFG = {
    'gravity_x': f32(0.0), 'gravity_y': f32(-10.0),
    'frame_time': f32(1.0 / 60.0), 'dt_ratio': f32(1.0), 'inv_dt': f32(60.0),
    'max_linear_correction': f32(0.2), 'max_angular_correction': f32(0.13962634),
    'max_translation': f32(0.5), 'max_rotation': f32(0.5),
    'velocity_threshold': f32(1.0), 'baumgarte': f32(0.2),
    'linear_slop': f32(0.005), 'linear_tol_sqr': f32(0.0001),
    'angular_tol_sqr': f32(0.0001), 'time_to_sleep': f32(0.5),
    'velocity_iterations': 8, 'position_iterations': 3,
    'warm_starting': 1, 'sleep_allowed': 1, 'prediction': 0, 'do_finalise': 0,
}

def new_world(n_isl=0, n_b=0, n_c=0):
    w = {
        'island_body_offsets': [0] * n_isl,
        'island_body_counts': [0] * n_isl,
        'island_contact_offsets': [0] * n_isl,
        'island_contact_counts': [0] * n_isl,
        'island_flags': [0] * n_isl,
        'body_pos_x': [f32(0.0)] * n_b,
        'body_pos_y': [f32(0.0)] * n_b,
        'body_angle': [f32(0.0)] * n_b,
        'body_lin_vel_x': [f32(0.0)] * n_b,
        'body_lin_vel_y': [f32(0.0)] * n_b,
        'body_ang_vel': [f32(0.0)] * n_b,
        'body_local_center_x': [f32(0.0)] * n_b,
        'body_local_center_y': [f32(0.0)] * n_b,
        'body_force_x': [f32(0.0)] * n_b,
        'body_force_y': [f32(0.0)] * n_b,
        'body_torque': [f32(0.0)] * n_b,
        'body_inv_mass': [f32(0.0)] * n_b,
        'body_inv_i': [f32(0.0)] * n_b,
        'body_lin_damp': [f32(0.0)] * n_b,
        'body_ang_damp': [f32(0.0)] * n_b,
        'body_sleep_time': [f32(0.0)] * n_b,
        'body_type': [BODY_TYPE_DYNAMIC] * n_b,
        'body_flags': [BODY_FLAG_SLEEPING_ALLOWED] * n_b,
        'out_sleep_status': [0] * n_b,
        'body_parent_rot': [f32(0.0)] * n_b,
        'body_parent_inv_m11': [f32(1.0)] * n_b,
        'body_parent_inv_m12': [f32(0.0)] * n_b,
        'body_parent_inv_m21': [f32(0.0)] * n_b,
        'body_parent_inv_m22': [f32(1.0)] * n_b,
        'body_parent_inv_m31': [f32(0.0)] * n_b,
        'body_parent_inv_m32': [f32(0.0)] * n_b,
        'body_orig_local_pos_x': [f32(0.0)] * n_b,
        'body_orig_local_pos_y': [f32(0.0)] * n_b,
        'body_orig_local_rot': [f32(0.0)] * n_b,
        'body_has_parent': [1] * n_b,
        'out_solved_pos_x': [f32(0.0)] * n_b,
        'out_solved_pos_y': [f32(0.0)] * n_b,
        'out_solved_angle': [f32(0.0)] * n_b,
        'c_index_a': [0] * n_c, 'c_index_b': [0] * n_c,
        'c_inv_mass_a': [f32(0.0)] * n_c, 'c_inv_mass_b': [f32(0.0)] * n_c,
        'c_inv_i_a': [f32(0.0)] * n_c, 'c_inv_i_b': [f32(0.0)] * n_c,
        'c_friction': [f32(0.5)] * n_c, 'c_restitution': [f32(0.0)] * n_c,
        'c_tangent_speed': [f32(0.0)] * n_c, 'c_radius_a': [f32(0.5)] * n_c,
        'c_radius_b': [f32(0.5)] * n_c,
        'c_local_normal_x': [f32(0.0)] * n_c, 'c_local_normal_y': [f32(1.0)] * n_c,
        'c_local_point_x': [f32(0.0)] * n_c, 'c_local_point_y': [f32(0.0)] * n_c,
        'c_point0_local_x': [f32(0.0)] * n_c, 'c_point0_local_y': [f32(0.0)] * n_c,
        'c_point1_local_x': [f32(0.0)] * n_c, 'c_point1_local_y': [f32(0.0)] * n_c,
        'c_point0_normal_impulse': [f32(0.0)] * n_c,
        'c_point0_tangent_impulse': [f32(0.0)] * n_c,
        'c_point1_normal_impulse': [f32(0.0)] * n_c,
        'c_point1_tangent_impulse': [f32(0.0)] * n_c,
        'c_manifold_type': [MANIFOLD_CIRCLES] * n_c,
        'c_point_count': [1] * n_c,
        'out_island_pos_solved': [0] * n_isl,
        'cfg': dict(DEFAULT_CFG),
    }
    return w

BODY_CTYPE = {
    'body_pos_x': ctypes.c_float, 'body_pos_y': ctypes.c_float, 'body_angle': ctypes.c_float,
    'body_lin_vel_x': ctypes.c_float, 'body_lin_vel_y': ctypes.c_float, 'body_ang_vel': ctypes.c_float,
    'body_local_center_x': ctypes.c_float, 'body_local_center_y': ctypes.c_float,
    'body_force_x': ctypes.c_float, 'body_force_y': ctypes.c_float, 'body_torque': ctypes.c_float,
    'body_inv_mass': ctypes.c_float, 'body_inv_i': ctypes.c_float,
    'body_lin_damp': ctypes.c_float, 'body_ang_damp': ctypes.c_float,
    'body_sleep_time': ctypes.c_float, 'body_type': ctypes.c_uint8,
    'body_flags': ctypes.c_uint8, 'out_sleep_status': ctypes.c_uint8,
    'body_parent_rot': ctypes.c_float,
    'body_parent_inv_m11': ctypes.c_float, 'body_parent_inv_m12': ctypes.c_float,
    'body_parent_inv_m21': ctypes.c_float, 'body_parent_inv_m22': ctypes.c_float,
    'body_parent_inv_m31': ctypes.c_float, 'body_parent_inv_m32': ctypes.c_float,
    'body_orig_local_pos_x': ctypes.c_float, 'body_orig_local_pos_y': ctypes.c_float,
    'body_orig_local_rot': ctypes.c_float, 'body_has_parent': ctypes.c_uint8,
    'out_solved_pos_x': ctypes.c_float, 'out_solved_pos_y': ctypes.c_float,
    'out_solved_angle': ctypes.c_float,
}
CONTACT_CTYPE = {
    'c_index_a': ctypes.c_uint32, 'c_index_b': ctypes.c_uint32,
    'c_inv_mass_a': ctypes.c_float, 'c_inv_mass_b': ctypes.c_float,
    'c_inv_i_a': ctypes.c_float, 'c_inv_i_b': ctypes.c_float,
    'c_friction': ctypes.c_float, 'c_restitution': ctypes.c_float,
    'c_tangent_speed': ctypes.c_float, 'c_radius_a': ctypes.c_float,
    'c_radius_b': ctypes.c_float,
    'c_local_normal_x': ctypes.c_float, 'c_local_normal_y': ctypes.c_float,
    'c_local_point_x': ctypes.c_float, 'c_local_point_y': ctypes.c_float,
    'c_point0_local_x': ctypes.c_float, 'c_point0_local_y': ctypes.c_float,
    'c_point1_local_x': ctypes.c_float, 'c_point1_local_y': ctypes.c_float,
    'c_point0_normal_impulse': ctypes.c_float, 'c_point0_tangent_impulse': ctypes.c_float,
    'c_point1_normal_impulse': ctypes.c_float, 'c_point1_tangent_impulse': ctypes.c_float,
    'c_manifold_type': ctypes.c_uint8, 'c_point_count': ctypes.c_uint8,
}
ISLAND_CTYPE = {
    'island_body_offsets': ctypes.c_uint32, 'island_body_counts': ctypes.c_uint32,
    'island_contact_offsets': ctypes.c_uint32, 'island_contact_counts': ctypes.c_uint32,
    'island_flags': ctypes.c_uint32, 'out_island_pos_solved': ctypes.c_uint8,
}

class NativeWorld:
    def __init__(self, w, scratch_cap=None, use_finalise=None):
        self.w = copy.deepcopy(w)
        self.n_isl = len(w['island_body_offsets'])
        self.n_b = len(w['body_pos_x'])
        self.n_c = len(w['c_index_a'])
        self.bufs = {}
        for mapping in (ISLAND_CTYPE, BODY_CTYPE, CONTACT_CTYPE):
            for key, ctype in mapping.items():
                arr = (ctype * max(1, len(w[key])))(*w[key])
                self.bufs[key] = arr
        # scratch
        if scratch_cap is None:
            scratch_cap = max(1, max(w['island_contact_counts']) if self.n_isl else 0)
        self.scratch_cap = scratch_cap
        self.scratch = (RawContactScratch * max(1, scratch_cap))()
        self.use_finalise = w['cfg']['do_finalise'] if use_finalise is None else use_finalise

    def snapshot(self):
        snap = {}
        for key, arr in self.bufs.items():
            snap[key] = list(arr)
        return snap

    def snapshot_bytes(self):
        return {key: ctypes.string_at(ctypes.addressof(arr), ctypes.sizeof(arr))
                for key, arr in self.bufs.items()}

    def build_args(self, isl_start=0, isl_end=None, overrides=None, zero_ptrs=None):
        if isl_end is None:
            isl_end = self.n_isl
        def addr(key):
            return ctypes.addressof(self.bufs[key])
        kwargs = {}
        for key in ISLAND_FIELDS:
            base = key[:-4]
            kwargs[key] = addr(base)
        for key in BODY_PTR_FIELDS:
            base = key[:-4]
            kwargs[key] = addr(base)
        for key in FINALISE_PTR_FIELDS:
            base = key[:-4]
            kwargs[key] = addr(base)
        for key in CONTACT_PTR_FIELDS:
            base = key[:-4]
            kwargs[key] = addr(base)
        kwargs['scratch_contacts_ptr'] = ctypes.addressof(self.scratch)
        cfg = self.w['cfg']
        for key in SCALAR_F32_FIELDS:
            kwargs[key] = cfg[key]
        cfg_u = {
            'velocity_iterations': cfg['velocity_iterations'],
            'position_iterations': cfg['position_iterations'],
            'warm_starting': cfg['warm_starting'],
            'sleep_allowed': cfg['sleep_allowed'],
            'prediction': cfg['prediction'],
            'do_finalise': cfg['do_finalise'],
            'island_start': isl_start,
            'island_end': isl_end,
            'total_islands': self.n_isl,
            'total_bodies': self.n_b,
            'total_contacts': self.n_c,
            'scratch_contact_cap': self.scratch_cap,
        }
        kwargs.update(cfg_u)
        if overrides:
            kwargs.update(overrides)
        if zero_ptrs:
            for p in zero_ptrs:
                kwargs[p] = 0
        return RawIslandSolveArgs(**kwargs)

    def read_results(self):
        res = {}
        for key, arr in self.bufs.items():
            res[key] = list(arr)
        return res

    def run(self, lib, isl_start=0, isl_end=None, overrides=None, zero_ptrs=None):
        args = self.build_args(isl_start, isl_end, overrides, zero_ptrs)
        rc = lib.physics_core_solve_islands(ctypes.byref(args))
        return rc, self.read_results()


def compare_results(ref, got, what='', tol=2e-4):
    keys = ['body_pos_x', 'body_pos_y', 'body_angle',
            'body_lin_vel_x', 'body_lin_vel_y', 'body_ang_vel',
            'body_sleep_time', 'out_sleep_status', 'out_island_pos_solved',
            'c_point0_normal_impulse', 'c_point0_tangent_impulse',
            'c_point1_normal_impulse', 'c_point1_tangent_impulse',
            'out_solved_pos_x', 'out_solved_pos_y', 'out_solved_angle']
    for key in keys:
        r = ref[key]; g = got[key]
        if len(r) != len(g):
            continue
        for i, (rv, gv) in enumerate(zip(r, g)):
            if isinstance(rv, int) and not isinstance(rv, float):
                assert int(gv) == int(rv), f"{what} {key}[{i}] ref={rv} got={gv}"
            elif key.startswith('out_solved_') or key.startswith('c_point'):
                if abs(gv - rv) > tol * max(1.0, abs(rv)):
                    raise AssertionError(f"{what} {key}[{i}] ref={rv!r} got={gv!r} diff={gv-rv}")
            else:
                if abs(gv - rv) > tol * max(1.0, abs(rv)):
                    raise AssertionError(f"{what} {key}[{i}] ref={rv!r} got={gv!r} diff={gv-rv}")


def solver_run_parity(lib, name, world, tol=5e-4, trace=None):
    nw = NativeWorld(world)
    rc, got = nw.run(lib)
    assert rc == STATUS_OK, (name, rc)
    ref = ref_solve(world, 0, len(world['island_body_offsets']), trace=trace)
    compare_results(ref, got, name, tol=tol)
    return got, ref


def make_lone_world():
    w = new_world(1, 2, 0)
    w['island_body_offsets'][0] = 0
    w['island_body_counts'][0] = 2
    w['island_flags'][0] = ISLAND_LONE
    w['body_pos_x'] = [f32(1.0), f32(-3.0)]
    w['body_pos_y'] = [f32(2.0), f32(4.0)]
    w['body_angle'] = [f32(0.3), f32(-0.7)]
    w['body_lin_vel_x'] = [f32(0.5), f32(-1.0)]
    w['body_lin_vel_y'] = [f32(0.0), f32(2.0)]
    w['body_ang_vel'] = [f32(0.2), f32(-0.4)]
    w['body_local_center_x'] = [f32(0.1), f32(-0.2)]
    w['body_local_center_y'] = [f32(0.05), f32(0.15)]
    w['body_force_x'] = [f32(2.0), f32(0.0)]
    w['body_force_y'] = [f32(1.0), f32(-3.0)]
    w['body_torque'] = [f32(0.3), f32(-0.2)]
    w['body_inv_mass'] = [f32(1.0), f32(2.0)]
    w['body_inv_i'] = [f32(0.5), f32(1.5)]
    w['body_lin_damp'] = [f32(0.1), f32(0.0)]
    w['body_ang_damp'] = [f32(0.05), f32(0.2)]
    w['body_sleep_time'] = [f32(0.49), f32(0.0)]
    w['body_flags'] = [
        BODY_FLAG_SLEEPING_ALLOWED,
        BODY_FLAG_SLEEPING_ALLOWED | BODY_FLAG_IGNORE_GRAVITY,
    ]
    return w


def make_sleep_lone_world():
    w = new_world(1, 3, 0)
    w['island_body_offsets'][0] = 0
    w['island_body_counts'][0] = 3
    w['island_flags'][0] = ISLAND_LONE
    w['body_type'] = [BODY_TYPE_DYNAMIC, BODY_TYPE_DYNAMIC, BODY_TYPE_STATIC]
    w['body_lin_vel_x'] = [f32(0.00001), f32(0.0), f32(0.0)]
    w['body_inv_mass'] = [f32(1.0), f32(1.0), f32(0.0)]
    w['body_inv_i'] = [f32(0.5), f32(0.5), f32(0.0)]
    w['body_sleep_time'] = [f32(0.049), f32(0.049), f32(0.2)]
    w['body_flags'] = [BODY_FLAG_SLEEPING_ALLOWED] * 3
    w['cfg']['gravity_y'] = f32(0.0)
    w['cfg']['time_to_sleep'] = f32(0.05)
    w['cfg']['linear_tol_sqr'] = f32(1.0)
    w['cfg']['angular_tol_sqr'] = f32(1.0)
    return w


def make_circle_contact_world(restitution=0.2, friction=0.4, warm=1, seed=1):
    rng = random.Random(seed)
    w = new_world(1, 2, 1)
    w['island_body_offsets'][0] = 0
    w['island_body_counts'][0] = 2
    w['island_contact_offsets'][0] = 0
    w['island_contact_counts'][0] = 1
    w['body_type'] = [BODY_TYPE_DYNAMIC, BODY_TYPE_STATIC]
    w['body_pos_x'] = [f32(0.0), f32(1.2)]
    w['body_pos_y'] = [f32(0.0), f32(0.0)]
    w['body_angle'] = [f32(0.1), f32(0.0)]
    w['body_lin_vel_x'] = [f32(rng.uniform(2.0, 6.0)), f32(0.0)]
    w['body_lin_vel_y'] = [f32(rng.uniform(-0.5, 0.5)), f32(0.0)]
    w['body_ang_vel'] = [f32(rng.uniform(-0.5, 0.5)), f32(0.0)]
    w['body_inv_mass'] = [f32(1.0), f32(0.0)]
    w['body_inv_i'] = [f32(0.5), f32(0.0)]
    w['body_flags'] = [BODY_FLAG_SLEEPING_ALLOWED, BODY_FLAG_SLEEPING_ALLOWED]
    w['c_index_a'] = [0]
    w['c_index_b'] = [1]
    w['c_inv_mass_a'] = [f32(1.0)]
    w['c_inv_mass_b'] = [f32(0.0)]
    w['c_inv_i_a'] = [f32(0.5)]
    w['c_inv_i_b'] = [f32(0.0)]
    w['c_radius_a'] = [f32(0.5)]
    w['c_radius_b'] = [f32(0.5)]
    w['c_restitution'] = [f32(restitution)]
    w['c_friction'] = [f32(friction)]
    w['c_tangent_speed'] = [f32(0.05)]
    w['c_local_point_x'] = [f32(0.0)]
    w['c_local_point_y'] = [f32(0.0)]
    w['c_point0_local_x'] = [f32(0.5)]
    w['c_point0_local_y'] = [f32(0.0)]
    w['c_point0_normal_impulse'] = [f32(0.8)]
    w['c_point0_tangent_impulse'] = [f32(-0.2)]
    w['cfg']['warm_starting'] = warm
    w['cfg']['dt_ratio'] = f32(0.75)
    return w


def make_face_world(mtype, pcount, seed=1, warm=1, rest=0.0):
    rng = random.Random(seed)
    w = new_world(1, 2, 1)
    w['island_body_offsets'][0] = 0
    w['island_body_counts'][0] = 2
    w['island_contact_offsets'][0] = 0
    w['island_contact_counts'][0] = 1
    w['body_type'] = [BODY_TYPE_DYNAMIC, BODY_TYPE_STATIC]
    w['body_pos_x'] = [f32(0.0), f32(0.0)]
    w['body_pos_y'] = [f32(0.02), f32(-1.1)]
    w['body_angle'] = [f32(0.15), f32(-0.1)]
    w['body_lin_vel_x'] = [f32(rng.uniform(-2, 2)), f32(0.0)]
    w['body_lin_vel_y'] = [f32(rng.uniform(-2, 1)), f32(0.0)]
    w['body_ang_vel'] = [f32(rng.uniform(-1, 1)), f32(0.0)]
    w['body_local_center_x'] = [f32(0.2), f32(0.0)]
    w['body_local_center_y'] = [f32(-0.1), f32(0.0)]
    w['body_inv_mass'] = [f32(1.0), f32(0.0)]
    w['body_inv_i'] = [f32(0.5), f32(0.0)]
    w['body_flags'] = [BODY_FLAG_SLEEPING_ALLOWED, BODY_FLAG_SLEEPING_ALLOWED]
    w['c_index_a'] = [0]
    w['c_index_b'] = [1]
    w['c_inv_mass_a'] = [f32(1.0)]
    w['c_inv_mass_b'] = [f32(0.0)]
    w['c_inv_i_a'] = [f32(0.5)]
    w['c_inv_i_b'] = [f32(0.0)]
    w['c_friction'] = [f32(0.35)]
    w['c_restitution'] = [f32(rest)]
    w['c_tangent_speed'] = [f32(0.05)]
    w['c_radius_a'] = [f32(0.05)]
    w['c_radius_b'] = [f32(0.05)]
    w['c_manifold_type'] = [mtype]
    w['c_point_count'] = [pcount]
    w['c_local_normal_x'] = [f32(0.0)]
    w['c_local_normal_y'] = [f32(1.0)]
    w['c_local_point_x'] = [f32(0.0)]
    w['c_local_point_y'] = [f32(0.0)]
    w['c_point0_local_x'] = [f32(0.3)]
    w['c_point0_local_y'] = [f32(-0.2)]
    w['c_point1_local_x'] = [f32(-0.3)]
    w['c_point1_local_y'] = [f32(-0.2)]
    w['c_point0_normal_impulse'] = [f32(rng.uniform(0, 1))]
    w['c_point0_tangent_impulse'] = [f32(rng.uniform(-0.3, 0.3))]
    w['c_point1_normal_impulse'] = [f32(rng.uniform(0, 1))]
    w['c_point1_tangent_impulse'] = [f32(rng.uniform(-0.3, 0.3))]
    w['cfg']['warm_starting'] = warm
    return w


def make_finalise_world():
    w = new_world(1, 2, 1)
    w['island_body_offsets'][0] = 0
    w['island_body_counts'][0] = 2
    w['island_contact_offsets'][0] = 0
    w['island_contact_counts'][0] = 1
    w['body_type'] = [BODY_TYPE_DYNAMIC, BODY_TYPE_DYNAMIC]
    w['body_pos_x'] = [f32(0.0), f32(1.05)]
    w['body_pos_y'] = [f32(0.02), f32(-0.01)]
    w['body_angle'] = [f32(0.2), f32(-0.35)]
    w['body_lin_vel_x'] = [f32(1.2), f32(-0.7)]
    w['body_lin_vel_y'] = [f32(-0.3), f32(0.4)]
    w['body_ang_vel'] = [f32(0.6), f32(-0.5)]
    w['body_local_center_x'] = [f32(0.1), f32(-0.05)]
    w['body_local_center_y'] = [f32(0.07), f32(0.03)]
    w['body_inv_mass'] = [f32(1.0), f32(2.0)]
    w['body_inv_i'] = [f32(0.5), f32(1.1)]
    w['body_flags'] = [0, 0]
    w['c_index_a'] = [0]
    w['c_index_b'] = [1]
    w['c_inv_mass_a'] = [f32(1.0)]
    w['c_inv_mass_b'] = [f32(2.0)]
    w['c_inv_i_a'] = [f32(0.5)]
    w['c_inv_i_b'] = [f32(1.1)]
    w['c_radius_a'] = [f32(0.5)]
    w['c_radius_b'] = [f32(0.5)]
    w['c_local_point_x'] = [f32(0.0)]
    w['c_local_point_y'] = [f32(0.0)]
    w['c_point0_local_x'] = [f32(0.5)]
    w['c_point0_local_y'] = [f32(0.0)]
    w['body_parent_rot'] = [f32(0.3), f32(-0.2)]
    w['body_orig_local_rot'] = [f32(0.1), f32(-0.4)]
    w['body_orig_local_pos_x'] = [f32(2.0), f32(-1.0)]
    w['body_orig_local_pos_y'] = [f32(-3.0), f32(4.5)]
    for i, (prot, px, py) in enumerate([(f32(0.3), f32(0.5), f32(-0.2)), (f32(-0.2), f32(-0.4), f32(0.8))]):
        c = f32(math.cos(prot))
        s = f32(math.sin(prot))
        w['body_parent_inv_m11'][i] = c
        w['body_parent_inv_m21'][i] = s
        w['body_parent_inv_m12'][i] = f32(-s)
        w['body_parent_inv_m22'][i] = c
        w['body_parent_inv_m31'][i] = f32(-(px * c + py * s))
        w['body_parent_inv_m32'][i] = f32(-(px * (-s) + py * c))
    w['body_has_parent'] = [1, 0]
    w['cfg']['do_finalise'] = 1
    return w


def test_solver_parity(lib):
    # Lone bodies: gravity/force/torque/damping/ignore-gravity/finalise.
    lone = make_lone_world()
    lone['cfg']['do_finalise'] = 1
    lone['body_has_parent'] = [1, 1]
    solver_run_parity(lib, 'lone', lone)

    # Sleep: lone trigger, contact-island minSleepTime trigger, disabled paths, CloseToPercent.
    got, _ = solver_run_parity(lib, 'sleep-lone', make_sleep_lone_world())
    assert got['out_sleep_status'] == [1, 1, 0]
    assert got['body_sleep_time'][0] == f32(0.065666668)

    w = new_world(1, 2, 1)
    w['island_body_offsets'][0] = 0
    w['island_body_counts'][0] = 2
    w['island_contact_offsets'][0] = 0
    w['island_contact_counts'][0] = 1
    w['body_type'] = [BODY_TYPE_DYNAMIC, BODY_TYPE_STATIC]
    w['body_pos_x'] = [f32(0.0), f32(1.2)]
    w['body_inv_mass'] = [f32(1.0), f32(0.0)]
    w['body_inv_i'] = [f32(0.5), f32(0.0)]
    w['body_sleep_time'] = [f32(0.049), f32(0.3)]
    w['body_flags'] = [BODY_FLAG_SLEEPING_ALLOWED, BODY_FLAG_SLEEPING_ALLOWED]
    w['c_index_a'] = [0]
    w['c_index_b'] = [1]
    w['c_inv_mass_a'] = [f32(1.0)]
    w['c_inv_mass_b'] = [f32(0.0)]
    w['c_inv_i_a'] = [f32(0.5)]
    w['c_inv_i_b'] = [f32(0.0)]
    w['c_point0_local_x'] = [f32(0.5)]
    w['c_point0_local_y'] = [f32(0.0)]
    w['cfg']['gravity_y'] = f32(0.0)
    w['cfg']['time_to_sleep'] = f32(0.05)
    w['cfg']['linear_tol_sqr'] = f32(1.0)
    w['cfg']['angular_tol_sqr'] = f32(1.0)
    got, _ = solver_run_parity(lib, 'sleep-contact', w)
    assert got['out_sleep_status'] == [1, 1]

    w_pred = copy.deepcopy(w)
    w_pred['cfg']['prediction'] = 1
    got, _ = solver_run_parity(lib, 'sleep-prediction', w_pred)
    assert got['out_sleep_status'] == [0, 0]
    assert got['body_sleep_time'] == [f32(0.049), f32(0.3)]

    w_off = copy.deepcopy(w)
    w_off['cfg']['sleep_allowed'] = 0
    got, _ = solver_run_parity(lib, 'sleep-disabled', w_off)
    assert got['out_sleep_status'] == [0, 0]

    # CloseToPercent early-out: old 1e-6 vs reset 0 skips write; time_to_sleep=0 still triggers.
    w_close = new_world(1, 1, 0)
    w_close['island_body_offsets'][0] = 0
    w_close['island_body_counts'][0] = 1
    w_close['island_flags'][0] = ISLAND_LONE
    w_close['body_inv_mass'] = [f32(1.0)]
    w_close['body_inv_i'] = [f32(0.5)]
    w_close['body_lin_vel_x'] = [f32(0.5)]
    w_close['body_sleep_time'] = [f32(0.000001)]
    w_close['body_flags'] = [BODY_FLAG_SLEEPING_ALLOWED]
    w_close['cfg']['gravity_y'] = f32(0.0)
    w_close['cfg']['time_to_sleep'] = f32(0.0)
    w_close['cfg']['linear_tol_sqr'] = f32(0.0001)
    got, _ = solver_run_parity(lib, 'sleep-close-to-percent', w_close)
    assert got['out_sleep_status'] == [1]
    assert got['body_sleep_time'][0] == f32(0.000001)

    # Pirate: even zero correction applies (-0, +0) along this rotated face.
    w_zero = make_face_world(MANIFOLD_FACE_A, 1, warm=0)
    w_zero['cfg'].update(velocity_iterations=0, baumgarte=0.0)
    w_zero['body_angle'] = [0.25, 0.25]
    w_zero['body_ang_vel'][0] = 0.0
    w_zero['body_pos_x'][1] = w_zero['body_pos_y'][1] = -0.0
    got, _ = solver_run_parity(lib, 'zero-correction-signed-zeros', w_zero)
    assert struct.pack('ff', got['body_pos_x'][1], got['body_pos_y'][1]) == struct.pack('ff', -0.0, 0.0)

    # Circles + warm starting + restitution + tangent speed.
    w_warm = make_circle_contact_world(restitution=0.6, warm=1, seed=4)
    w_warm['cfg']['velocity_iterations'] = 1
    got_warm, _ = solver_run_parity(lib, 'circles-warm-rest', w_warm)
    w_cold = copy.deepcopy(w_warm)
    w_cold['cfg']['warm_starting'] = 0
    got_cold, _ = solver_run_parity(lib, 'circles-cold-rest', w_cold)
    assert got_warm['body_lin_vel_x'][0] != got_cold['body_lin_vel_x'][0]
    assert got_warm['c_point0_normal_impulse'][0] != got_cold['c_point0_normal_impulse'][0]
    w_rest0 = make_circle_contact_world(restitution=0.0, warm=1, seed=4)
    w_rest0['cfg']['velocity_iterations'] = 1
    got_rest0, _ = solver_run_parity(lib, 'circles-rest0', w_rest0)
    assert got_warm['body_lin_vel_x'][0] != got_rest0['body_lin_vel_x'][0]

    # Contact inv mass override (KinematicController-style pre-adjusted GetInvMass).
    w_km = copy.deepcopy(w_warm)
    w_km['body_type'] = [BODY_TYPE_KINEMATIC_CONTROLLER, BODY_TYPE_DYNAMIC]
    w_km['body_inv_mass'] = [f32(0.5), f32(0.25)]
    w_km['body_inv_i'] = [f32(0.75), f32(0.4)]
    w_km['c_inv_mass_a'] = [f32(0.0)]
    w_km['c_inv_mass_b'] = [f32(0.25)]
    w_km['c_inv_i_a'] = [f32(0.75)]
    w_km['c_inv_i_b'] = [f32(0.4)]
    solver_run_parity(lib, 'kinematic-controller-invmass', w_km)

    # FaceA / FaceB, 1-point and 2-point.
    for i in range(4):
        solver_run_parity(lib, f'faceA1-{i}', make_face_world(MANIFOLD_FACE_A, 1, seed=10 + i,
                                                               warm=i % 2, rest=0.3 if i % 2 else 0.0))
        solver_run_parity(lib, f'faceB1-{i}', make_face_world(MANIFOLD_FACE_B, 1, seed=40 + i,
                                                               warm=i % 2, rest=0.25 if i % 2 else 0.0))
    for i in range(6):
        solver_run_parity(lib, f'faceA2-{i}', make_face_world(MANIFOLD_FACE_A, 2, seed=100 + i,
                                                               warm=i % 2, rest=0.4 if i % 2 else 0.0))
        solver_run_parity(lib, f'faceB2-{i}', make_face_world(MANIFOLD_FACE_B, 2, seed=200 + i,
                                                               warm=i % 2, rest=0.3 if i % 2 else 0.0))

    # 2-point Murty LCP cases 1-4 and ill-conditioned downgrade coverage.
    cases_hit = set()
    illcond_seen = False
    for seed in range(200):
        rng = random.Random(9000 + seed)
        w = new_world(1, 2, 1)
        w['island_body_offsets'][0] = 0
        w['island_body_counts'][0] = 2
        w['island_contact_offsets'][0] = 0
        w['island_contact_counts'][0] = 1
        w['body_type'] = [BODY_TYPE_DYNAMIC, BODY_TYPE_DYNAMIC]
        w['body_pos_x'] = [f32(rng.uniform(-0.3, 0.3)), f32(rng.uniform(-0.3, 0.3))]
        w['body_pos_y'] = [f32(rng.uniform(-0.3, 0.3)), f32(rng.uniform(-0.3, 0.3))]
        w['body_angle'] = [f32(rng.uniform(-1, 1)), f32(rng.uniform(-1, 1))]
        w['body_lin_vel_x'] = [f32(rng.uniform(-5, 5)), f32(rng.uniform(-5, 5))]
        w['body_lin_vel_y'] = [f32(rng.uniform(-5, 5)), f32(rng.uniform(-5, 5))]
        w['body_ang_vel'] = [f32(rng.uniform(-4, 4)), f32(rng.uniform(-4, 4))]
        w['body_local_center_x'] = [f32(rng.uniform(-0.3, 0.3)), f32(rng.uniform(-0.3, 0.3))]
        w['body_local_center_y'] = [f32(rng.uniform(-0.3, 0.3)), f32(rng.uniform(-0.3, 0.3))]
        w['body_inv_mass'] = [f32(rng.uniform(0.5, 2)), f32(rng.uniform(0.5, 2))]
        w['body_inv_i'] = [f32(rng.uniform(0.2, 1.5)), f32(rng.uniform(0.2, 1.5))]
        w['body_flags'] = [0, 0]
        w['c_index_a'] = [0]
        w['c_index_b'] = [1]
        w['c_inv_mass_a'] = [w['body_inv_mass'][0]]
        w['c_inv_mass_b'] = [w['body_inv_mass'][1]]
        w['c_inv_i_a'] = [w['body_inv_i'][0]]
        w['c_inv_i_b'] = [w['body_inv_i'][1]]
        w['c_friction'] = [f32(rng.uniform(0, 0.8))]
        w['c_restitution'] = [f32(rng.choice([0.0, 0.2, 0.6]))]
        w['c_tangent_speed'] = [f32(rng.uniform(-0.2, 0.2))]
        w['c_radius_a'] = [f32(0.05)]
        w['c_radius_b'] = [f32(0.05)]
        w['c_manifold_type'] = [rng.choice([MANIFOLD_FACE_A, MANIFOLD_FACE_B])]
        w['c_point_count'] = [2]
        w['c_local_normal_x'] = [f32(rng.choice([0.0, 0.3, -0.4]))]
        w['c_local_normal_y'] = [f32(0.9)]
        w['c_local_point_x'] = [f32(rng.uniform(-0.1, 0.1))]
        w['c_local_point_y'] = [f32(rng.uniform(-0.1, 0.1))]
        w['c_point0_local_x'] = [f32(rng.uniform(-0.5, 0.5))]
        w['c_point0_local_y'] = [f32(rng.uniform(-0.5, 0.5))]
        w['c_point1_local_x'] = [f32(rng.uniform(-0.5, 0.5))]
        w['c_point1_local_y'] = [f32(rng.uniform(-0.5, 0.5))]
        w['c_point0_normal_impulse'] = [f32(rng.uniform(0, 2))]
        w['c_point0_tangent_impulse'] = [f32(rng.uniform(-0.5, 0.5))]
        w['c_point1_normal_impulse'] = [f32(rng.uniform(0, 2))]
        w['c_point1_tangent_impulse'] = [f32(rng.uniform(-0.5, 0.5))]
        w['cfg']['velocity_iterations'] = rng.choice([1, 4, 8])
        w['cfg']['warm_starting'] = rng.choice([0, 1])
        w['cfg']['gravity_y'] = f32(rng.choice([0.0, -10.0]))
        trace = []
        solver_run_parity(lib, f'random-2pt-{seed}', w, trace=trace)
        for t in trace:
            if t[0] == 'case':
                cases_hit.add(t[3])
            else:
                illcond_seen = True
    assert cases_hit == {1, 2, 3, 4}, cases_hit
    assert illcond_seen

    # Explicit ill-conditioned duplicate-point block -> effective 1 point, point1 untouched.
    w_ill = make_face_world(MANIFOLD_FACE_A, 2, seed=555, warm=1)
    w_ill['c_point1_local_x'] = list(w_ill['c_point0_local_x'])
    w_ill['c_point1_local_y'] = list(w_ill['c_point0_local_y'])
    orig_p1_ni = w_ill['c_point1_normal_impulse'][0]
    orig_p1_ti = w_ill['c_point1_tangent_impulse'][0]
    got_ill, _ = solver_run_parity(lib, 'ill-conditioned', w_ill)
    assert got_ill['c_point1_normal_impulse'][0] == orig_p1_ni
    assert got_ill['c_point1_tangent_impulse'][0] == orig_p1_ti

    # Position solver: early-out and max-iteration failure.
    w_fin = make_finalise_world()
    got_fin, _ = solver_run_parity(lib, 'finalise', w_fin, tol=1e-3)
    assert got_fin['out_solved_pos_x'][1] == f32(0.0)
    assert got_fin['out_solved_pos_y'][1] == f32(0.0)

    w_pos_early = copy.deepcopy(w_fin)
    w_pos_early['cfg']['do_finalise'] = 0
    w_pos_early['cfg']['position_iterations'] = 1
    w_pos_early['body_pos_y'] = [f32(-0.02), f32(1.0)]
    got_early, _ = solver_run_parity(lib, 'position-early', w_pos_early)
    assert got_early['out_island_pos_solved'] == [1]

    w_pos_none = copy.deepcopy(w_pos_early)
    w_pos_none['cfg']['position_iterations'] = 0
    got_none, _ = solver_run_parity(lib, 'position-iter0', w_pos_none)
    assert got_none['out_island_pos_solved'] == [0]

    w_deep = copy.deepcopy(w_pos_early)
    w_deep['cfg']['position_iterations'] = 1
    w_deep['cfg']['max_linear_correction'] = f32(0.05)
    w_deep['body_pos_x'] = [f32(0.0), f32(-0.5)]
    got_deep, _ = solver_run_parity(lib, 'position-deep-not-solved', w_deep)
    assert got_deep['out_island_pos_solved'] == [0]


def test_solver_fallback_invalid(lib):
    w = make_face_world(MANIFOLD_FACE_A, 1, seed=77)
    nw = NativeWorld(w)

    def assert_fallback(label, mutate=None, overrides=None):
        if mutate is not None:
            mutate()
        snap = nw.snapshot_bytes()
        args = nw.build_args(overrides=overrides)
        rc = lib.physics_core_solve_islands(ctypes.byref(args))
        assert rc == STATUS_FALLBACK, (label, rc)
        assert nw.snapshot_bytes() == snap, f"fallback mutated outputs: {label}"

    # Invalid manifold types.
    for mt in (0, 4, 255):
        def set_mt(mt=mt):
            nw.bufs['c_manifold_type'][0] = mt
        assert_fallback(f'manifold-{mt}', set_mt)
        nw.bufs['c_manifold_type'][0] = MANIFOLD_FACE_A
    # Invalid point counts.
    for pc in (0, 3, 255):
        def set_pc(pc=pc):
            nw.bufs['c_point_count'][0] = pc
        assert_fallback(f'pointcount-{pc}', set_pc)
        nw.bufs['c_point_count'][0] = 1
    # Invalid contact body indices.
    for field, val in (('c_index_a', 2), ('c_index_b', 2), ('c_index_a', 0xFFFFFFFF)):
        def set_idx(field=field, val=val):
            nw.bufs[field][0] = val
        assert_fallback(f'index-{field}-{val}', set_idx)
        nw.bufs[field][0] = 0 if field == 'c_index_a' else 1
    # Scratch too small.
    assert_fallback('scratch-too-small', overrides={'scratch_contact_cap': 0})
    # Non-finite config/body/contact/finalise inputs.
    def set_cfg_inf():
        nw.w['cfg']['gravity_x'] = float('inf')
    assert_fallback('config-inf', set_cfg_inf)
    nw.w['cfg']['gravity_x'] = f32(0.0)
    nw.bufs['body_pos_x'][0] = float('inf')
    assert_fallback('body-pos-inf')
    nw.bufs['body_pos_x'][0] = f32(0.0)
    nw.bufs['c_radius_a'][0] = float('nan')
    assert_fallback('contact-radius-nan')
    nw.bufs['c_radius_a'][0] = f32(0.05)
    nw.bufs['body_type'][0] = 1
    assert_fallback('invalid-body-type')
    nw.bufs['body_type'][0] = BODY_TYPE_DYNAMIC
    # Finalise non-finite parent input.
    nw.bufs['body_parent_inv_m11'][0] = float('inf')
    assert_fallback('finalise-parent-inf', overrides={'do_finalise': 1})
    nw.bufs['body_parent_inv_m11'][0] = f32(1.0)

    # Invalid args: null args pointer.
    snap = nw.snapshot_bytes()
    assert lib.physics_core_solve_islands(None) == STATUS_INVALID_ARGS
    assert nw.snapshot_bytes() == snap

    # Null required pointers (all structural fields).
    for ptr_field in ISLAND_FIELDS + BODY_PTR_FIELDS + CONTACT_PTR_FIELDS + ['scratch_contacts_ptr']:
        args = nw.build_args(zero_ptrs=[ptr_field])
        rc = lib.physics_core_solve_islands(ctypes.byref(args))
        assert rc == STATUS_INVALID_ARGS, (ptr_field, rc)
        assert nw.snapshot_bytes() == snap, ptr_field
    # Null finalise pointer when do_finalise != 0.
    for ptr_field in FINALISE_PTR_FIELDS:
        args = nw.build_args(overrides={'do_finalise': 1}, zero_ptrs=[ptr_field])
        assert lib.physics_core_solve_islands(ctypes.byref(args)) == STATUS_INVALID_ARGS, ptr_field
        assert nw.snapshot_bytes() == snap, ptr_field
    # Null finalise pointers are ignored when do_finalise == 0.
    args = nw.build_args(overrides={'do_finalise': 0}, zero_ptrs=FINALISE_PTR_FIELDS)
    assert lib.physics_core_solve_islands(ctypes.byref(args)) == STATUS_OK
    # restore snapshot for next checks by recreating world
    nw = NativeWorld(w)
    snap = nw.snapshot_bytes()
    # Bad island ranges.
    for overrides in (
        {'island_start': 0, 'island_end': 2},
        {'island_start': 2, 'island_end': 1},
        {'island_start': 1, 'island_end': 1, 'island_end_override_ignore': 0},
    ):
        if 'island_end_override_ignore' in overrides:
            continue
        args = nw.build_args(overrides=overrides)
        assert lib.physics_core_solve_islands(ctypes.byref(args)) == STATUS_INVALID_ARGS
        assert nw.snapshot_bytes() == snap
    # Empty valid island range returns OK with zero mutations.
    args = nw.build_args(overrides={'island_start': 1, 'island_end': 1})
    assert lib.physics_core_solve_islands(ctypes.byref(args)) == STATUS_OK
    assert nw.snapshot_bytes() == snap
    # Island descriptor offset/count out of range.
    nw.bufs['island_body_counts'][0] = 99
    snap2 = nw.snapshot_bytes()
    assert lib.physics_core_solve_islands(ctypes.byref(nw.build_args())) == STATUS_INVALID_ARGS
    assert nw.snapshot_bytes() == snap2
    nw.bufs['island_body_counts'][0] = 2
    nw.bufs['island_contact_offsets'][0] = 1
    snap3 = nw.snapshot_bytes()
    assert lib.physics_core_solve_islands(ctypes.byref(nw.build_args())) == STATUS_INVALID_ARGS
    assert nw.snapshot_bytes() == snap3

    # Lone island with zero contacts allows null contact arrays/scratch.
    w_lone = new_world(1, 1, 0)
    w_lone['island_body_offsets'][0] = 0
    w_lone['island_body_counts'][0] = 1
    w_lone['island_flags'][0] = ISLAND_LONE
    w_lone['body_inv_mass'] = [f32(1.0)]
    w_lone['body_inv_i'] = [f32(0.5)]
    nwl = NativeWorld(w_lone)
    args = nwl.build_args(zero_ptrs=CONTACT_PTR_FIELDS + ['scratch_contacts_ptr'])
    assert lib.physics_core_solve_islands(ctypes.byref(args)) == STATUS_OK


def make_multi_island_world(n_islands, bodies_per_island, contacts_per_island, contact_island_count=None):
    if contact_island_count is None:
        contact_island_count = n_islands
    n_b = n_islands * bodies_per_island
    n_c = contact_island_count * contacts_per_island
    w = new_world(n_islands, n_b, n_c)
    total_b = 0
    total_c = 0
    for isl in range(n_islands):
        b_off = total_b
        c_off = total_c
        isl_contacts = contacts_per_island if isl < contact_island_count else 0
        w['island_body_offsets'][isl] = b_off
        w['island_body_counts'][isl] = bodies_per_island
        w['island_contact_offsets'][isl] = c_off
        w['island_contact_counts'][isl] = isl_contacts
        w['island_flags'][isl] = 0 if isl_contacts > 0 else ISLAND_LONE
        base_x = f32(isl * 10.0)
        for bi in range(bodies_per_island):
            g = b_off + bi
            w['body_pos_x'][g] = f32(base_x + (0.0 if bi == 0 else 0.9 * bi))
            w['body_pos_y'][g] = f32(0.0 if bi == 0 else 0.02 * bi)
            w['body_angle'][g] = f32(0.03 * bi)
            w['body_lin_vel_x'][g] = f32(0.0 if bi == 0 else 0.1 * bi)
            w['body_lin_vel_y'][g] = f32(0.0 if bi == 0 else -0.05 * bi)
            w['body_ang_vel'][g] = f32(0.0 if bi == 0 else 0.02 * bi)
            w['body_inv_mass'][g] = f32(0.0 if bi == 0 else 1.0 / bi)
            w['body_inv_i'][g] = f32(0.0 if bi == 0 else 0.5 / bi)
            w['body_type'][g] = BODY_TYPE_STATIC if bi == 0 else BODY_TYPE_DYNAMIC
            w['body_flags'][g] = 0 if bi == 0 else BODY_FLAG_SLEEPING_ALLOWED
        for ci in range(isl_contacts):
            cg = c_off + ci
            bi = 1 + (ci % max(1, bodies_per_island - 1))
            w['c_index_a'][cg] = bi
            w['c_index_b'][cg] = 0
            w['c_inv_mass_a'][cg] = w['body_inv_mass'][b_off + bi]
            w['c_inv_mass_b'][cg] = f32(0.0)
            w['c_inv_i_a'][cg] = w['body_inv_i'][b_off + bi]
            w['c_inv_i_b'][cg] = f32(0.0)
            w['c_radius_a'][cg] = f32(0.5)
            w['c_radius_b'][cg] = f32(0.5)
            w['c_friction'][cg] = f32(0.3)
            w['c_restitution'][cg] = f32(0.1)
            w['c_manifold_type'][cg] = MANIFOLD_CIRCLES
            w['c_point_count'][cg] = 1
            w['c_local_normal_x'][cg] = f32(1.0)
            w['c_local_normal_y'][cg] = f32(0.0)
            w['c_local_point_x'][cg] = f32(0.0)
            w['c_local_point_y'][cg] = f32(0.0)
            w['c_point0_local_x'][cg] = f32(0.0)
            w['c_point0_local_y'][cg] = f32(0.0)
        total_b += bodies_per_island
        total_c += isl_contacts
    w['cfg']['gravity_y'] = f32(0.0)
    w['cfg']['velocity_iterations'] = 8
    w['cfg']['position_iterations'] = 3
    w['cfg']['sleep_allowed'] = 0
    w['cfg']['prediction'] = 0
    w['cfg']['warm_starting'] = 1
    return w


def test_solver_late_impulse(lib):
    # The first body rests against a wall. A second contact pushes it into that
    # wall later in the pass, so the first constraint must be revisited.
    # Pirate: an unchanged last contact must not hide the earlier velocity change.
    world = make_multi_island_world(1, 4, 3)
    world['body_pos_x'] = [0.0, 1.0, 2.0, -1.0]
    world['body_pos_y'] = world['body_lin_vel_y'] = world['body_ang_vel'] = [0.0] * 4
    world['c_index_b'][1] = 1
    world['c_inv_mass_b'][1] = world['body_inv_mass'][1]
    world['c_inv_i_b'][1] = world['body_inv_i'][1]
    world['c_restitution'] = [0.0] * 3
    for speed in (1.0, 1e-6):
        world['body_lin_vel_x'] = [0.0, 0.0, f32(-speed), 0.0]
        for iterations in (1, 2, 8, 32):
            world['cfg']['velocity_iterations'] = iterations
            got, ref = solver_run_parity(lib, f"late-impulse-{speed}-{iterations}", world)
            impulse = got['c_point0_normal_impulse'][0]
            assert (impulse > 0) == (iterations > 1)
            assert abs(impulse - ref['c_point0_normal_impulse'][0]) <= speed * 1e-5
            assert got['c_point0_normal_impulse'][2] == 0.0
    print("solver late and small impulses OK")


def test_solver_concurrency(lib):
    world = make_multi_island_world(16, 2, 1)
    nw = NativeWorld(world)
    cap = max(1, max(world['island_contact_counts']))
    errors = []
    barrier = threading.Barrier(8)

    def worker(tid):
        try:
            scratch = (RawContactScratch * cap)()
            isl_start = tid * 2
            isl_end = isl_start + 2
            args = nw.build_args(isl_start, isl_end,
                                 overrides={'scratch_contacts_ptr': ctypes.addressof(scratch)})
            args_ptr = ctypes.byref(args)
            barrier.wait()
            for _ in range(200):
                rc = lib.physics_core_solve_islands(args_ptr)
                assert rc == STATUS_OK, (tid, rc)
        except Exception as exc:
            errors.append((tid, repr(exc)))

    threads = [threading.Thread(target=worker, args=(tid,)) for tid in range(8)]
    for t in threads:
        t.start()
    for t in threads:
        t.join()
    assert not errors, errors[:4]
    got = nw.read_results()

    # Sequential 200 calls over all islands must produce the same per-island result.
    seq = NativeWorld(world)
    args = seq.build_args(0, 16)
    args_ptr = ctypes.byref(args)
    for _ in range(200):
        assert lib.physics_core_solve_islands(args_ptr) == STATUS_OK
    ref = seq.read_results()
    compare_results(ref, got, 'solver-concurrency', tol=1e-5)
    for key in ('body_pos_x', 'body_pos_y', 'body_angle', 'body_lin_vel_x', 'body_lin_vel_y', 'body_ang_vel'):
        for v in got[key]:
            assert math.isfinite(v), (key, v)


def test_solver_bench(lib):
    world = make_multi_island_world(75, 5, 2, contact_island_count=62)
    # 62 contact islands * 2 = 124 contacts; 13 lone islands; 75*5=375 bodies.
    assert len(world['c_index_a']) == 124
    assert len(world['body_pos_x']) == 375

    nw = NativeWorld(world)
    args = nw.build_args(0, 75)
    args_ptr = ctypes.byref(args)
    for _ in range(10):
        assert lib.physics_core_solve_islands(args_ptr) == STATUS_OK
    reps = 200
    t0 = time.perf_counter()
    for _ in range(reps):
        assert lib.physics_core_solve_islands(args_ptr) == STATUS_OK
    one_t = (time.perf_counter() - t0) * 1e6 / reps

    def run_6t():
        nw6 = NativeWorld(world)
        ranges = []
        base = 75 // 6
        rem = 75 % 6
        cur = 0
        for tid in range(6):
            cnt = base + (1 if tid < rem else 0)
            ranges.append((cur, cur + cnt))
            cur += cnt
        errors = []
        start_event = threading.Event()
        cap = max(1, max(world['island_contact_counts']))

        def worker(tid):
            try:
                scratch = (RawContactScratch * cap)()
                a = nw6.build_args(ranges[tid][0], ranges[tid][1],
                                   overrides={'scratch_contacts_ptr': ctypes.addressof(scratch)})
                aptr = ctypes.byref(a)
                start_event.wait()
                for _ in range(reps):
                    rc = lib.physics_core_solve_islands(aptr)
                    assert rc == STATUS_OK, (tid, rc)
            except Exception as exc:
                errors.append((tid, repr(exc)))

        threads = [threading.Thread(target=worker, args=(tid,)) for tid in range(6)]
        for t in threads:
            t.start()
        time.sleep(0.003)
        tstart = time.perf_counter()
        start_event.set()
        for t in threads:
            t.join()
        elapsed = time.perf_counter() - tstart
        assert not errors, errors
        return elapsed * 1e6 / reps

    six_t = min(run_6t() for _ in range(3))
    print(f"[bench] Solver 75 islands/375 bodies/124 contacts: 1t={one_t:.2f} us, 6t={six_t:.2f} us")
    return one_t, six_t


def test_solver(lib):
    test_solver_parity(lib)
    test_solver_late_impulse(lib)
    test_solver_fallback_invalid(lib)
    test_solver_concurrency(lib)
    test_solver_bench(lib)


def main():
    if len(sys.argv) < 2:
        print("usage: physics_stress.py <path-to-libphysics_core.dylib>", file=sys.stderr)
        sys.exit(2)
    lib_path = sys.argv[1]
    header_path = os.path.join(os.path.dirname(os.path.abspath(lib_path)), "physics_core.h")
    check_header(header_path)
    lib = load_lib(lib_path)
    assert lib.physics_core_abi_version() == 1
    assert lib.physics_core_abi_layout_probe(None, None) == 0
    test_bvh(lib)
    test_solver(lib)
    print("ALL PHYSICS STRESS TESTS PASSED")


if __name__ == "__main__":
    main()
