#!/usr/bin/env python3
"""ABI layout, solver parity, validation, concurrency and benchmark tests for libpath_core."""
import ctypes
import math
import os
import struct
import sys
import threading
import time

STATUS_PATH = 0
STATUS_NO_PATH = 1
STATUS_FALLBACK = 2
STATUS_INVALID_ARGS = -1

FLAG_INVALID = 1 << 0
FLAG_SPACE = 1 << 1
FLAG_DOOR = 1 << 2
FLAG_ACCESS = 1 << 3
FLAG_CLIMB = 1 << 4

NATIVE_FLAG_OVERFLOW = 1 << 14
NATIVE_FLAG_CROSS_GRID = 1 << 15
NATIVE_FLAG_SENTINELS = NATIVE_FLAG_OVERFLOW | NATIVE_FLAG_CROSS_GRID

REQ_ACCESS = 1 << 0
REQ_PRYING = 1 << 1
REQ_SMASHING = 1 << 2
REQ_CLIMBING = 1 << 3
REQ_INTERACT = 1 << 4
REQ_BLOB = 1 << 5

SOLVE_FLAG_VALIDATE_INDICES = 1

SENTINEL_ROUTE = -777
SENTINEL_COUNT = -888


class RawPathArgs(ctypes.Structure):
    _fields_ = [
        ("center_x_ptr", ctypes.c_uint64),
        ("center_y_ptr", ctypes.c_uint64),
        ("node_flags_ptr", ctypes.c_uint64),
        ("node_layer_ptr", ctypes.c_uint64),
        ("node_mask_ptr", ctypes.c_uint64),
        ("node_damage_ptr", ctypes.c_uint64),
        ("neighbor_count_ptr", ctypes.c_uint64),
        ("neighbors_ptr", ctypes.c_uint64),
        ("stamp_ptr", ctypes.c_uint64),
        ("g_score_ptr", ctypes.c_uint64),
        ("came_from_ptr", ctypes.c_uint64),
        ("heap_f_ptr", ctypes.c_uint64),
        ("heap_node_ptr", ctypes.c_uint64),
        ("visited_ptr", ctypes.c_uint64),
        ("out_route_ptr", ctypes.c_uint64),
        ("out_counts_ptr", ctypes.c_uint64),
        ("node_count", ctypes.c_uint32),
        ("neighbor_stride", ctypes.c_uint32),
        ("heap_cap", ctypes.c_uint32),
        ("visited_cap", ctypes.c_uint32),
        ("out_route_cap", ctypes.c_uint32),
        ("start_node", ctypes.c_int32),
        ("end_node", ctypes.c_int32),
        ("current_stamp", ctypes.c_int32),
        ("node_limit", ctypes.c_uint32),
        ("req_layer", ctypes.c_int32),
        ("req_mask", ctypes.c_int32),
        ("req_flags", ctypes.c_uint32),
        ("end_x", ctypes.c_float),
        ("end_y", ctypes.c_float),
        ("distance_sq", ctypes.c_float),
        ("bfs_pick_seed", ctypes.c_uint32),
        ("solve_flags", ctypes.c_uint32),
        ("_pad0", ctypes.c_uint32),
    ]


PTR_FIELDS = [
    ("center_x_ptr", "center_x"),
    ("center_y_ptr", "center_y"),
    ("node_flags_ptr", "node_flags"),
    ("node_layer_ptr", "node_layer"),
    ("node_mask_ptr", "node_mask"),
    ("node_damage_ptr", "node_damage"),
    ("neighbor_count_ptr", "neighbor_count"),
    ("neighbors_ptr", "neighbors"),
    ("stamp_ptr", "stamp"),
    ("g_score_ptr", "g_score"),
    ("came_from_ptr", "came_from"),
    ("heap_f_ptr", "heap_f"),
    ("heap_node_ptr", "heap_node"),
    ("visited_ptr", "visited"),
    ("out_route_ptr", "out_route"),
    ("out_counts_ptr", "out_counts"),
]

REQUIRED_PTR_FIELDS = [
    "center_x_ptr", "center_y_ptr", "node_flags_ptr", "node_layer_ptr",
    "node_mask_ptr", "node_damage_ptr", "neighbor_count_ptr", "neighbors_ptr",
    "stamp_ptr", "g_score_ptr", "came_from_ptr", "heap_f_ptr", "heap_node_ptr",
    "out_route_ptr", "out_counts_ptr",
]

_F32_STRUCT = struct.Struct("<f")


def f32(x):
    return _F32_STRUCT.unpack(_F32_STRUCT.pack(float(x)))[0]


OCTILE_K = f32(f32(1.41) - f32(2.0))
HEURISTIC_SCALE = f32(f32(1.0) + f32(f32(1.0) / f32(1000.0)))


def ref_octile(ax, ay, bx, by):
    dx = f32(abs(f32(ax - bx)))
    dy = f32(abs(f32(ay - by)))
    md = dx if dx < dy else dy
    return f32(f32(dx + dy) + f32(OCTILE_K * md))


def ref_tile_modifier(end_flags, end_layer, end_mask, end_damage,
                      req_layer, req_mask, req_flags):
    if (end_flags & FLAG_SPACE) != 0:
        return 0.0
    modifier = f32(1.0)
    if (req_layer & end_mask) != 0 or (req_mask & end_layer) != 0:
        is_door = (end_flags & FLAG_DOOR) != 0
        is_access = (end_flags & FLAG_ACCESS) != 0
        is_climb = (end_flags & FLAG_CLIMB) != 0
        if is_door and not is_access and (req_flags & REQ_INTERACT) != 0:
            return f32(modifier + f32(0.5))
        if is_door and is_access and (req_flags & REQ_PRYING) != 0:
            return f32(modifier + f32(10.0))
        if (req_flags & REQ_SMASHING) != 0 and end_damage > 0.0:
            return f32(f32(modifier + f32(10.0)) + f32(end_damage / f32(100.0)))
        if is_climb and (req_flags & REQ_CLIMBING) != 0:
            return f32(modifier + f32(0.5))
        return 0.0
    return modifier


def ref_tile_cost(g, start, end, cfg):
    modifier = ref_tile_modifier(
        g.flags[end], g.layer[end], g.mask[end], g.damage[end],
        cfg["req_layer"], cfg["req_mask"], cfg["req_flags"],
    )
    if modifier == 0.0:
        return 0.0
    return f32(modifier * ref_octile(g.cx[end], g.cy[end], g.cx[start], g.cy[start]))


class Graph:
    def __init__(self, w, h, diagonal=True, dirs=None):
        self.w = w
        self.h = h
        self.n = w * h
        self.cx = [f32(i % w) for i in range(self.n)]
        self.cy = [f32(i // w) for i in range(self.n)]
        self.flags = [0] * self.n
        self.layer = [0] * self.n
        self.mask = [0] * self.n
        self.damage = [f32(0.0)] * self.n
        if dirs is None:
            if diagonal:
                dirs = [(-1, -1), (0, -1), (1, -1), (-1, 0),
                        (1, 0), (-1, 1), (0, 1), (1, 1)]
            else:
                dirs = [(0, -1), (-1, 0), (1, 0), (0, 1)]
        self.adj = [[] for _ in range(self.n)]
        for y in range(h):
            for x in range(w):
                i = y * w + x
                row = self.adj[i]
                for dx, dy in dirs:
                    nx = x + dx
                    ny = y + dy
                    if 0 <= nx < w and 0 <= ny < h:
                        row.append(ny * w + nx)

    def id(self, x, y):
        return y * self.w + x


class Buffers:
    def __init__(self, g, stride=16, heap_cap=None, visited_cap=None, out_route_cap=None):
        self.g = g
        self.n = g.n
        self.stride = stride
        max_deg = max(len(a) for a in g.adj)
        assert max_deg <= stride, (max_deg, stride)

        self.center_x = (ctypes.c_float * self.n)(*g.cx)
        self.center_y = (ctypes.c_float * self.n)(*g.cy)
        self.node_flags = (ctypes.c_uint16 * self.n)(*g.flags)
        self.node_layer = (ctypes.c_int32 * self.n)(*g.layer)
        self.node_mask = (ctypes.c_int32 * self.n)(*g.mask)
        self.node_damage = (ctypes.c_float * self.n)(*g.damage)

        counts = [len(a) for a in g.adj]
        flat = [-1] * (self.n * stride)
        for i, a in enumerate(g.adj):
            base = i * stride
            for k, nb in enumerate(a):
                flat[base + k] = nb
        self.neighbor_count = (ctypes.c_int32 * self.n)(*counts)
        self.neighbors = (ctypes.c_int32 * (self.n * stride))(*flat)
        if self.n * stride == 0:
            self.neighbors = (ctypes.c_int32 * 1)()

        self.stamp = (ctypes.c_int32 * self.n)()
        self.g_score = (ctypes.c_float * self.n)(*([777.0] * self.n))
        self.came_from = (ctypes.c_int32 * self.n)(*([4242] * self.n))
        if heap_cap is None:
            heap_cap = max(64, self.n * 8 + 8)
        if visited_cap is None:
            visited_cap = self.n
        if out_route_cap is None:
            out_route_cap = self.n
        self.heap_cap = heap_cap
        self.visited_cap = visited_cap
        self.out_route_cap = out_route_cap
        self.heap_f = (ctypes.c_float * heap_cap)(*([-1.0] * heap_cap))
        self.heap_node = (ctypes.c_int32 * heap_cap)(*([-1] * heap_cap))
        self.visited = (ctypes.c_int32 * visited_cap)(*([-7] * visited_cap))
        self.out_route = (ctypes.c_int32 * out_route_cap)(*([SENTINEL_ROUTE] * out_route_cap))
        self.out_counts = (ctypes.c_int32 * 4)(*([SENTINEL_COUNT] * 4))

    def build_args(self, cfg):
        kwargs = {
            ptr: ctypes.addressof(getattr(self, attr))
            for ptr, attr in PTR_FIELDS
        }
        for key, val in cfg.items():
            if key not in kwargs:
                kwargs[key] = val
        return RawPathArgs(**kwargs)

    def snapshot(self):
        return {
            "stamp": list(self.stamp),
            "g_score": list(self.g_score),
            "came_from": list(self.came_from),
            "heap_f": list(self.heap_f),
            "heap_node": list(self.heap_node),
            "visited": list(self.visited),
            "out_route": list(self.out_route),
            "out_counts": list(self.out_counts),
        }


def make_cfg(buf, start, end, stamp, **overrides):
    cfg = {
        "node_count": buf.n,
        "neighbor_stride": buf.stride,
        "heap_cap": buf.heap_cap,
        "visited_cap": buf.visited_cap,
        "out_route_cap": buf.out_route_cap,
        "start_node": start,
        "end_node": end,
        "current_stamp": stamp,
        "node_limit": 512,
        "req_layer": 0,
        "req_mask": 0,
        "req_flags": 0,
        "end_x": f32(0.0),
        "end_y": f32(0.0),
        "distance_sq": f32(0.0),
        "bfs_pick_seed": 0,
        "solve_flags": SOLVE_FLAG_VALIDATE_INDICES,
        "_pad0": 0,
    }
    for key, val in overrides.items():
        if key in ("end_x", "end_y", "distance_sq"):
            val = f32(val)
        cfg[key] = val
    return cfg


def ref_validate(cfg, is_bfs):
    if cfg["node_count"] == 0 or cfg["neighbor_stride"] == 0:
        return False
    if cfg["heap_cap"] == 0 or cfg["out_route_cap"] == 0:
        return False
    if cfg["current_stamp"] <= 0:
        return False
    if is_bfs and cfg["visited_cap"] == 0:
        return False
    start = cfg["start_node"]
    n = cfg["node_count"]
    if start < 0 or start >= n:
        return False
    if not is_bfs:
        end = cfg["end_node"]
        if end < 0 or end >= n:
            return False
    return True


def ref_fallback():
    return (STATUS_FALLBACK, None, None)


def ref_no_path(expanded):
    return (STATUS_NO_PATH, (0, expanded, 0, -1), None)


def ref_path(route, expanded, visited_count, target):
    return (STATUS_PATH, (len(route), expanded, visited_count, target), route)


def heap_push(hf, hn, key, node):
    hf.append(key)
    hn.append(node)
    i = len(hf) - 1
    while i > 0:
        parent = (i - 1) // 2
        if hf[i] < hf[parent]:
            hf[i], hf[parent] = hf[parent], hf[i]
            hn[i], hn[parent] = hn[parent], hn[i]
            i = parent
        else:
            break


def heap_pop(hf, hn):
    top_f = hf[0]
    top_n = hn[0]
    new_len = len(hf) - 1
    if new_len > 0:
        last_f = hf[new_len]
        last_n = hn[new_len]
        hf.pop()
        hn.pop()
        i = 0
        while 2 * i + 1 < new_len:
            left = 2 * i + 1
            right = left + 1
            smallest = left
            if right < new_len and hf[right] < hf[left]:
                smallest = right
            if hf[smallest] < last_f:
                hf[i] = hf[smallest]
                hn[i] = hn[smallest]
                i = smallest
            else:
                break
        hf[i] = last_f
        hn[i] = last_n
    else:
        hf.pop()
        hn.pop()
    return top_f, top_n


def ref_astar(g, cfg):
    if not ref_validate(cfg, False):
        return (STATUS_INVALID_ARGS, None, None)

    n = cfg["node_count"]
    stride = cfg["neighbor_stride"]
    stamp_val = cfg["current_stamp"]
    validate = (cfg["solve_flags"] & SOLVE_FLAG_VALIDATE_INDICES) != 0
    start = cfg["start_node"]
    end = cfg["end_node"]

    start_flags = g.flags[start]
    if (start_flags & FLAG_INVALID) != 0:
        return ref_no_path(0)
    end_flags = g.flags[end]
    if (end_flags & FLAG_INVALID) != 0:
        return ref_no_path(0)
    if (start_flags & NATIVE_FLAG_SENTINELS) != 0:
        return ref_fallback()
    if (end_flags & NATIVE_FLAG_SENTINELS) != 0:
        return ref_fallback()

    end_cx = g.cx[end]
    end_cy = g.cy[end]
    stamps = {start: stamp_val}
    gs = {start: f32(0.0)}
    cf = {start: -1}
    hf = [f32(0.0)]
    hn = [start]

    expanded = 0
    arrived = False
    current = start
    node_limit = cfg["node_limit"]

    while len(hf) > 0 and expanded < node_limit:
        _, current = heap_pop(hf, hn)
        expanded += 1
        cx = g.cx[current]
        cy = g.cy[current]
        ex = f32(cx - cfg["end_x"])
        ey = f32(cy - cfg["end_y"])
        in_distance = (cfg["distance_sq"] > 0.0 and
                       f32(f32(ex * ex) + f32(ey * ey)) <= cfg["distance_sq"])
        if in_distance or current == end:
            arrived = True
            break

        if (g.flags[current] & NATIVE_FLAG_SENTINELS) != 0:
            return ref_fallback()

        nb_count = len(g.adj[current])
        if nb_count < 0 or nb_count > stride:
            return (STATUS_INVALID_ARGS if validate else STATUS_FALLBACK, None, None)

        current_g = gs[current]
        for nb in g.adj[current]:
            if nb < 0 or nb >= n:
                return (STATUS_INVALID_ARGS if validate else STATUS_FALLBACK, None, None)
            if (g.flags[nb] & FLAG_INVALID) != 0:
                continue
            tc = ref_tile_cost(g, current, nb, cfg)
            if tc == 0.0:
                continue
            gval = f32(current_g + tc)
            if stamps.get(nb, None) == stamp_val and gval >= gs[nb]:
                continue
            stamps[nb] = stamp_val
            gs[nb] = gval
            cf[nb] = current
            h = f32(ref_octile(end_cx, end_cy, g.cx[nb], g.cy[nb]) * HEURISTIC_SCALE)
            if len(hf) >= cfg["heap_cap"]:
                return ref_fallback()
            heap_push(hf, hn, f32(gval + h), nb)

    if not arrived:
        return ref_no_path(expanded)

    route = []
    walk = current
    while walk != -1:
        if len(route) >= cfg["out_route_cap"] or len(route) >= n:
            return ref_fallback()
        route.append(walk)
        walk = cf[walk]
    route.reverse()
    return ref_path(route, expanded, 0, current)


def ref_bfs(g, cfg):
    if not ref_validate(cfg, True):
        return (STATUS_INVALID_ARGS, None, None)

    n = cfg["node_count"]
    stride = cfg["neighbor_stride"]
    stamp_val = cfg["current_stamp"]
    validate = (cfg["solve_flags"] & SOLVE_FLAG_VALIDATE_INDICES) != 0
    start = cfg["start_node"]

    start_flags = g.flags[start]
    if (start_flags & FLAG_INVALID) != 0:
        return ref_no_path(0)
    if (start_flags & NATIVE_FLAG_SENTINELS) != 0:
        return ref_fallback()

    stamps = {start: stamp_val}
    gs = {start: f32(0.0)}
    cf = {start: -1}
    visited = [start]
    hf = [f32(0.0)]
    hn = [start]

    expanded = 0
    node_limit = cfg["node_limit"]
    while len(hf) > 0 and expanded < node_limit:
        _, current = heap_pop(hf, hn)
        expanded += 1

        if (g.flags[current] & NATIVE_FLAG_SENTINELS) != 0:
            return ref_fallback()

        nb_count = len(g.adj[current])
        if nb_count < 0 or nb_count > stride:
            return (STATUS_INVALID_ARGS if validate else STATUS_FALLBACK, None, None)

        current_g = gs[current]
        for nb in g.adj[current]:
            if nb < 0 or nb >= n:
                return (STATUS_INVALID_ARGS if validate else STATUS_FALLBACK, None, None)
            if (g.flags[nb] & FLAG_INVALID) != 0:
                continue
            tc = ref_tile_cost(g, current, nb, cfg)
            if tc == 0.0:
                continue
            gval = f32(current_g + tc)
            was_stamped = stamps.get(nb, None) == stamp_val
            if was_stamped and gval >= gs[nb]:
                continue
            if not was_stamped:
                if len(visited) >= cfg["visited_cap"]:
                    return ref_fallback()
                visited.append(nb)
            stamps[nb] = stamp_val
            gs[nb] = gval
            cf[nb] = current
            if len(hf) >= cfg["heap_cap"]:
                return ref_fallback()
            heap_push(hf, hn, gval, nb)

    if len(visited) == 0:
        return ref_no_path(expanded)

    target = visited[cfg["bfs_pick_seed"] % len(visited)]
    route = []
    walk = target
    while walk != -1:
        if len(route) >= cfg["out_route_cap"] or len(route) >= n:
            return ref_fallback()
        route.append(walk)
        walk = cf[walk]
    route.reverse()
    return ref_path(route, expanded, len(visited), target)


def call_solver(lib, buf, cfg, solver):
    args = buf.build_args(cfg)
    if solver == "astar":
        return lib.path_core_solve_astar(ctypes.byref(args))
    return lib.path_core_solve_bfs(ctypes.byref(args))


def read_result(buf, status):
    counts = (
        int(buf.out_counts[0]),
        int(buf.out_counts[1]),
        int(buf.out_counts[2]),
        int(buf.out_counts[3]),
    )
    route = None
    if status == STATUS_PATH:
        route = [int(x) for x in buf.out_route[:counts[0]]]
    return status, counts, route


def solve_case(lib, g, buf, solver, cfg, label=""):
    before_counts = list(buf.out_counts)
    status = call_solver(lib, buf, cfg, solver)
    ref = ref_astar(g, cfg) if solver == "astar" else ref_bfs(g, cfg)
    assert status == ref[0], f"{label} {solver}: status {status} != ref {ref[0]} cfg={cfg}"
    if ref[0] in (STATUS_PATH, STATUS_NO_PATH):
        _, counts, route = read_result(buf, status)
        assert counts == ref[1], f"{label} {solver}: counts {counts} != ref {ref[1]} cfg={cfg}"
        if status == STATUS_PATH:
            assert route == ref[2], (
                f"{label} {solver}: route {route[:20]}... != ref {ref[2][:20]}... (len {len(route)} vs {len(ref[2])})"
            )
            assert route[0] == cfg["start_node"], f"{label}: route does not start at start_node"
            assert route[-1] == counts[3], f"{label}: route does not end at chosen target"
            for a, b in zip(route, route[1:]):
                assert b in g.adj[a], f"{label}: disconnected route step {a}->{b}"
                assert (g.flags[b] & FLAG_INVALID) == 0, f"{label}: route enters invalid node {b}"
    else:
        # FALLBACK and INVALID_ARGS must leave out_counts untouched.
        assert list(buf.out_counts) == before_counts, (
            f"{label} {solver}: status {status} mutated out_counts"
        )
    return status, ref


def test_abi_layout(lib, lib_path):
    assert lib.path_core_abi_version() == 1
    assert ctypes.sizeof(RawPathArgs) == 200, ctypes.sizeof(RawPathArgs)
    assert ctypes.alignment(RawPathArgs) == 8, ctypes.alignment(RawPathArgs)
    assert RawPathArgs._fields_ and len(RawPathArgs._fields_) == 34

    header_path = os.path.join(os.path.dirname(os.path.abspath(lib_path)), "path_core.h")
    assert os.path.exists(header_path), f"missing generated header {header_path}"
    header = open(header_path, "r", encoding="utf-8").read()
    assert "typedef struct path_core_RawPathArgs" in header
    assert "sizeof(path_core_RawPathArgs) == 200" in header
    assert "alignof(path_core_RawPathArgs) == 8" in header
    assert "extern uint32_t path_core_abi_version(void);" in header
    assert "extern int32_t path_core_solve_astar(const path_core_RawPathArgs *args);" in header
    assert "extern int32_t path_core_solve_bfs(const path_core_RawPathArgs *args);" in header


def test_open_grid(lib):
    g = Graph(10, 10, diagonal=True)
    buf = Buffers(g, stride=16)
    cfg = make_cfg(buf, 0, 99, stamp=1, node_limit=512)
    status, _ = solve_case(lib, g, buf, "astar", cfg, "open-grid-astar")
    assert status == STATUS_PATH
    counts = tuple(int(x) for x in buf.out_counts)
    route = [int(x) for x in buf.out_route[:counts[0]]]
    assert route == [0, 11, 22, 33, 44, 55, 66, 77, 88, 99], route
    assert counts[3] == 99

    # A* does not require visited_ptr.
    a2 = buf.build_args(make_cfg(buf, 0, 99, stamp=2, node_limit=512))
    a2.visited_ptr = 0
    a2.visited_cap = 0
    rc = lib.path_core_solve_astar(ctypes.byref(a2))
    assert rc == STATUS_PATH
    counts2 = tuple(int(x) for x in buf.out_counts)
    route2 = [int(x) for x in buf.out_route[:counts2[0]]]
    assert route2 == route
    assert counts2[1] == counts[1] and counts2[2] == 0 and counts2[3] == 99

    # validate=0 must produce identical results on valid data.
    cfg_fast = make_cfg(buf, 0, 99, stamp=3, node_limit=512, solve_flags=0)
    status_fast, _ = solve_case(lib, g, buf, "astar", cfg_fast, "open-grid-validate0")
    assert status_fast == STATUS_PATH
    assert list(buf.out_route[:counts[0]]) == route

    for seed in (0, 1, 17, 63, 12345):
        bcfg = make_cfg(buf, 0, 99, stamp=seed + 10, node_limit=512, bfs_pick_seed=seed)
        bstatus, ref = solve_case(lib, g, buf, "bfs", bcfg, f"open-grid-bfs-seed-{seed}")
        assert bstatus == STATUS_PATH
        counts = tuple(int(x) for x in buf.out_counts)
        route = [int(x) for x in buf.out_route[:counts[0]]]
        assert route == ref[2]
        assert route[0] == 0
        assert counts[3] == ref[1][3]
        assert counts[2] == ref[1][2]
        # BFS target is deterministic visited[seed % visited_count].
        assert counts[3] in set(route)
        assert route[-1] == counts[3]

    # BFS ignores end_node (even out of range or -1).
    for bogus_end in (-1, 999):
        bcfg = make_cfg(buf, 0, bogus_end, stamp=200 + bogus_end + 1,
                        node_limit=64, bfs_pick_seed=7)
        solve_case(lib, g, buf, "bfs", bcfg, f"bfs-ignores-end-{bogus_end}")


def test_walls_and_invalid(lib):
    g = Graph(7, 7, diagonal=False)
    # Vertical wall at x=3 except gap at y=0.
    for y in range(1, 7):
        g.flags[g.id(3, y)] = FLAG_INVALID
    buf = Buffers(g, stride=16)
    start = g.id(0, 3)
    end = g.id(6, 3)
    cfg = make_cfg(buf, start, end, stamp=1, node_limit=512)
    status, _ = solve_case(lib, g, buf, "astar", cfg, "walls-detour")
    assert status == STATUS_PATH
    counts = tuple(int(x) for x in buf.out_counts)
    route = [int(x) for x in buf.out_route[:counts[0]]]
    assert route[0] == start and route[-1] == end
    assert all((g.flags[i] & FLAG_INVALID) == 0 for i in route)
    assert g.id(3, 0) in route  # must use the gap

    # Completely sealed wall -> NO_PATH with expanded count reported.
    g2 = Graph(7, 7, diagonal=False)
    for y in range(7):
        g2.flags[g2.id(3, y)] = FLAG_INVALID
    buf2 = Buffers(g2, stride=16)
    cfg2 = make_cfg(buf2, g2.id(0, 3), g2.id(6, 3), stamp=1, node_limit=512)
    status, ref = solve_case(lib, g2, buf2, "astar", cfg2, "walls-sealed")
    assert status == STATUS_NO_PATH
    assert tuple(buf2.out_counts) == (0, ref[1][1], 0, -1)
    assert ref[1][1] > 0

    # Invalid start / end -> NO_PATH with zero counts.
    g3 = Graph(3, 1, diagonal=False)
    g3.flags[1] = FLAG_INVALID
    buf3 = Buffers(g3, stride=16)
    cfg_s = make_cfg(buf3, 1, 2, stamp=1)
    status, _ = solve_case(lib, g3, buf3, "astar", cfg_s, "invalid-start")
    assert status == STATUS_NO_PATH
    assert tuple(buf3.out_counts) == (0, 0, 0, -1)

    cfg_e = make_cfg(buf3, 0, 1, stamp=2)
    status, _ = solve_case(lib, g3, buf3, "astar", cfg_e, "invalid-end")
    assert status == STATUS_NO_PATH
    assert tuple(buf3.out_counts) == (0, 0, 0, -1)

    # Neighbor skip: invalid middle node blocks the only 1D route.
    cfg_blocked = make_cfg(buf3, 0, 2, stamp=3)
    status, _ = solve_case(lib, g3, buf3, "astar", cfg_blocked, "invalid-middle")
    assert status == STATUS_NO_PATH


def sync_node(g, buf, idx):
    buf.node_flags[idx] = g.flags[idx]
    buf.node_layer[idx] = g.layer[idx]
    buf.node_mask[idx] = g.mask[idx]
    buf.node_damage[idx] = g.damage[idx]


def test_space_doors_smashing_climb(lib):
    # Space is never traversable as an edge target.
    g = Graph(3, 1, diagonal=False)
    g.flags[1] = FLAG_SPACE
    buf = Buffers(g, stride=16)
    cfg = make_cfg(buf, 0, 2, stamp=1)
    status, _ = solve_case(lib, g, buf, "astar", cfg, "space-blocked")
    assert status == STATUS_NO_PATH

    # Space with a collision mask still returns 0.
    g.flags[1] = FLAG_SPACE
    g.mask[1] = 1
    sync_node(g, buf, 1)
    cfg = make_cfg(buf, 0, 2, stamp=2, req_layer=1, req_flags=REQ_INTERACT)
    status, _ = solve_case(lib, g, buf, "astar", cfg, "space-priority")
    assert status == STATUS_NO_PATH
    # start == end still succeeds.
    cfg_same = make_cfg(buf, 0, 0, stamp=3)
    status, _ = solve_case(lib, g, buf, "astar", cfg_same, "start-eq-end")
    assert status == STATUS_PATH
    assert tuple(buf.out_counts) == (1, 1, 0, 0)
    assert int(buf.out_route[0]) == 0

    # Door without access requires Interact.
    gd = Graph(3, 1, diagonal=False)
    gd.flags[1] = FLAG_DOOR
    gd.mask[1] = 1
    gd.damage[1] = f32(50.0)
    bufd = Buffers(gd, stride=16)
    for stamp, flags_val, expect in (
        (1, 0, STATUS_NO_PATH),
        (2, REQ_INTERACT, STATUS_PATH),
        (3, REQ_INTERACT | REQ_SMASHING, STATUS_PATH),
        (4, REQ_PRYING, STATUS_NO_PATH),
        (5, REQ_CLIMBING, STATUS_NO_PATH),
    ):
        cfg = make_cfg(bufd, 0, 2, stamp=stamp, req_layer=1, req_flags=flags_val)
        status, _ = solve_case(lib, gd, bufd, "astar", cfg, f"door-interact-{flags_val}")
        assert status == expect

    # Access door requires Prying; Interact alone does not open it.
    ga = Graph(3, 1, diagonal=False)
    ga.flags[1] = FLAG_DOOR | FLAG_ACCESS
    ga.mask[1] = 1
    bufa = Buffers(ga, stride=16)
    for stamp, flags_val, expect in (
        (1, 0, STATUS_NO_PATH),
        (2, REQ_INTERACT, STATUS_NO_PATH),
        (3, REQ_PRYING, STATUS_PATH),
        (4, REQ_PRYING | REQ_INTERACT, STATUS_PATH),
    ):
        cfg = make_cfg(bufa, 0, 2, stamp=stamp, req_layer=1, req_flags=flags_val)
        status, _ = solve_case(lib, ga, bufa, "astar", cfg, f"door-access-{flags_val}")
        assert status == expect

    # Smashing: damage > 0 required, modifier 10 + damage/100.
    gs = Graph(3, 2, diagonal=False)
    # Top path uses damaged node 1 (damage 50); bottom path uses node 4 (damage 500).
    gs.mask[1] = 1
    gs.damage[1] = f32(50.0)
    gs.mask[4] = 1
    gs.damage[4] = f32(500.0)
    bufs = Buffers(gs, stride=16)
    cfg = make_cfg(bufs, 0, 2, stamp=1, req_layer=1, req_flags=REQ_SMASHING)
    status, _ = solve_case(lib, gs, bufs, "astar", cfg, "smashing-top-cheaper")
    assert status == STATUS_PATH
    counts = tuple(int(x) for x in bufs.out_counts)
    route = [int(x) for x in bufs.out_route[:counts[0]]]
    assert route == [0, 1, 2], route

    # Zero damage does not allow smashing.
    gsd = Graph(3, 1, diagonal=False)
    gsd.mask[1] = 1
    gsd.damage[1] = f32(0.0)
    bufsd = Buffers(gsd, stride=16)
    cfg = make_cfg(bufsd, 0, 2, stamp=1, req_layer=1, req_flags=REQ_SMASHING)
    status, _ = solve_case(lib, gsd, bufsd, "astar", cfg, "smashing-zero-damage")
    assert status == STATUS_NO_PATH

    # Climbing requires Climbing flag, collision can come from req_mask & layer.
    gc = Graph(3, 1, diagonal=False)
    gc.flags[1] = FLAG_CLIMB
    gc.layer[1] = 2
    bufc = Buffers(gc, stride=16)
    for stamp, req_mask, flags_val, expect in (
        (1, 0, 0, STATUS_PATH),          # no collision at all
        (2, 2, 0, STATUS_NO_PATH),       # collision, no climbing permission
        (3, 2, REQ_CLIMBING, STATUS_PATH),
        (4, 2, REQ_CLIMBING | REQ_INTERACT, STATUS_PATH),
    ):
        cfg = make_cfg(bufc, 0, 2, stamp=stamp, req_mask=req_mask, req_flags=flags_val)
        status, _ = solve_case(lib, gc, bufc, "astar", cfg, f"climb-{req_mask}-{flags_val}")
        assert status == expect

    # BFS also respects space/doors/climbing.
    bg = Graph(3, 1, diagonal=False)
    bg.flags[1] = FLAG_CLIMB
    bg.mask[1] = 1
    bbuf = Buffers(bg, stride=16)
    cfg_no = make_cfg(bbuf, 0, -1, stamp=1, req_layer=1, bfs_pick_seed=0)
    status, _ = solve_case(lib, bg, bbuf, "bfs", cfg_no, "bfs-climb-blocked")
    assert status == STATUS_PATH  # BFS still returns route to start/frontier
    assert tuple(bbuf.out_counts) == (1, 1, 1, 0)

    cfg_yes = make_cfg(bbuf, 0, -1, stamp=2, req_layer=1, req_flags=REQ_CLIMBING,
                       bfs_pick_seed=2)
    status, _ = solve_case(lib, bg, bbuf, "bfs", cfg_yes, "bfs-climb-allowed")
    assert status == STATUS_PATH
    counts = tuple(int(x) for x in bbuf.out_counts)
    route = [int(x) for x in bbuf.out_route[:counts[0]]]
    assert route[-1] == 2 and route == [0, 1, 2]


def test_distance_arrival(lib):
    g = Graph(11, 1, diagonal=False)
    buf = Buffers(g, stride=16)
    # End at x=10, radius 3 -> arrival node should have distance^2 <= 9.
    cfg = make_cfg(buf, 0, 10, stamp=1, end_x=10.0, end_y=0.0, distance_sq=9.0)
    status, _ = solve_case(lib, g, buf, "astar", cfg, "distance-radius-3")
    assert status == STATUS_PATH
    counts = tuple(int(x) for x in buf.out_counts)
    route = [int(x) for x in buf.out_route[:counts[0]]]
    chosen = counts[3]
    assert route[-1] == chosen
    dx = g.cx[chosen] - 10.0
    dy = g.cy[chosen] - 0.0
    assert dx * dx + dy * dy <= 9.0 + 1e-5
    assert chosen != 10 or True
    assert chosen in (7, 8, 9, 10)

    # distance_sq <= 0 disables the check and reaches end_node.
    for val in (0.0, -1.0):
        cfg = make_cfg(buf, 0, 10, stamp=2 + int(abs(val)), end_x=10.0,
                       end_y=0.0, distance_sq=val)
        status, _ = solve_case(lib, g, buf, "astar", cfg, f"distance-disabled-{val}")
        assert status == STATUS_PATH
        counts = tuple(int(x) for x in buf.out_counts)
        assert counts[3] == 10
        assert int(buf.out_route[counts[0] - 1]) == 10

    # Start already inside arrival radius -> [start], expanded=1.
    cfg = make_cfg(buf, 8, 10, stamp=5, end_x=10.0, end_y=0.0, distance_sq=4.0)
    status, _ = solve_case(lib, g, buf, "astar", cfg, "distance-start-inside")
    assert status == STATUS_PATH
    counts = tuple(int(x) for x in buf.out_counts)
    assert counts == (1, 1, 0, 8), counts
    assert int(buf.out_route[0]) == 8

    # Arrival radius must not trigger when far.
    cfg = make_cfg(buf, 0, 10, stamp=6, end_x=10.0, end_y=0.0, distance_sq=1.0)
    status, _ = solve_case(lib, g, buf, "astar", cfg, "distance-radius-1")
    assert status == STATUS_PATH
    counts = tuple(int(x) for x in buf.out_counts)
    assert counts[3] in (9, 10)

    # Heuristic uses end_node center, not request target end_x/end_y.
    cfg = make_cfg(buf, 0, 10, stamp=7, end_x=999.0, end_y=-999.0, distance_sq=0.0)
    status, _ = solve_case(lib, g, buf, "astar", cfg, "heuristic-end-node-center")
    assert status == STATUS_PATH
    counts = tuple(int(x) for x in buf.out_counts)
    assert counts[3] == 10
    assert [int(x) for x in buf.out_route[:counts[0]]] == list(range(11))


def test_revisit_and_ties(lib):
    # Nodes 1 and 2 tie in BFS. Visiting 2 later must improve 3 without appending it twice.
    g = Graph(7, 1)
    g.cx = [0, 1, 0, 0, 2, 10, 5]
    g.cy = [0, 0, 1, 2, 0, 0, 5]
    g.adj = [[1, 2, 5, 6], [0, 3], [0, 3], [1, 2, 4], [3], [0], [0]]
    buf = Buffers(g)
    for limit, parent in ((2, 1), (3, 2)):
        cfg = make_cfg(buf, 0, -1, stamp=limit, node_limit=limit, bfs_pick_seed=5)
        status, _ = solve_case(lib, g, buf, "bfs", cfg, f"revisit-{limit}")
        assert status == STATUS_PATH
        assert list(buf.visited[:buf.out_counts[2]]) == [0, 1, 2, 5, 6, 3]
        assert list(buf.out_route[:buf.out_counts[0]]) == [0, parent, 3]

    cfg = make_cfg(buf, 0, 4, stamp=4)
    status, _ = solve_case(lib, g, buf, "astar", cfg, "revisit-astar")
    assert status == STATUS_PATH
    assert list(buf.out_route[:buf.out_counts[0]]) == [0, 2, 3, 4]


def test_node_limit(lib):
    g = Graph(20, 1, diagonal=False)
    buf = Buffers(g, stride=16)

    for limit in (0, 1, 5):
        cfg = make_cfg(buf, 0, 19, stamp=limit + 1, node_limit=limit)
        status, ref = solve_case(lib, g, buf, "astar", cfg, f"astar-limit-{limit}")
        assert status == STATUS_NO_PATH, (limit, status)
        assert tuple(buf.out_counts) == (0, limit, 0, -1)
        assert ref[1][1] == limit

    cfg = make_cfg(buf, 0, 19, stamp=10, node_limit=25)
    status, _ = solve_case(lib, g, buf, "astar", cfg, "astar-limit-enough")
    assert status == STATUS_PATH

    # BFS with tiny/zero node limit returns route to start with expanded == limit.
    for limit in (0, 1, 3):
        cfg = make_cfg(buf, 0, -1, stamp=limit + 20, node_limit=limit, bfs_pick_seed=1)
        status, ref = solve_case(lib, g, buf, "bfs", cfg, f"bfs-limit-{limit}")
        assert status == STATUS_PATH
        counts = tuple(int(x) for x in buf.out_counts)
        assert counts[1] == limit
        assert counts[0] >= 1


def test_sentinels_and_fallbacks(lib):
    g = Graph(3, 1, diagonal=False)
    buf = Buffers(g, stride=16)

    for bit_name, bit in (("overflow", NATIVE_FLAG_OVERFLOW),
                          ("cross-grid", NATIVE_FLAG_CROSS_GRID)):
        g.flags[0] = bit
        sync_node(g, buf, 0)
        cfg = make_cfg(buf, 0, 2, stamp=1)
        status, _ = solve_case(lib, g, buf, "astar", cfg, f"start-sentinel-{bit_name}")
        assert status == STATUS_FALLBACK
        status, _ = solve_case(lib, g, buf, "bfs", cfg, f"bfs-start-sentinel-{bit_name}")
        assert status == STATUS_FALLBACK
        g.flags[0] = 0
        sync_node(g, buf, 0)

    for bit_name, bit in (("overflow", NATIVE_FLAG_OVERFLOW),
                          ("cross-grid", NATIVE_FLAG_CROSS_GRID)):
        g.flags[2] = bit
        sync_node(g, buf, 2)
        cfg = make_cfg(buf, 0, 2, stamp=2)
        status, _ = solve_case(lib, g, buf, "astar", cfg, f"end-sentinel-{bit_name}")
        assert status == STATUS_FALLBACK
        g.flags[2] = 0
        sync_node(g, buf, 2)

    # Popped middle node sentinel trips FALLBACK for both solvers.
    g.flags[1] = NATIVE_FLAG_OVERFLOW
    sync_node(g, buf, 1)
    cfg = make_cfg(buf, 0, 2, stamp=3)
    status, _ = solve_case(lib, g, buf, "astar", cfg, "popped-sentinel-astar")
    assert status == STATUS_FALLBACK
    cfg = make_cfg(buf, 0, 2, stamp=4)
    status, _ = solve_case(lib, g, buf, "bfs", cfg, "popped-sentinel-bfs")
    assert status == STATUS_FALLBACK
    g.flags[1] = 0
    sync_node(g, buf, 1)

    # Heap cap too small -> FALLBACK (start fits, first neighbor push overflows).
    g2 = Graph(5, 5, diagonal=False)
    buf2 = Buffers(g2, stride=16, heap_cap=1)
    cfg = make_cfg(buf2, 0, 24, stamp=1, node_limit=512)
    status, _ = solve_case(lib, g2, buf2, "astar", cfg, "astar-heap-fallback")
    assert status == STATUS_FALLBACK
    cfg = make_cfg(buf2, 0, -1, stamp=2, node_limit=512)
    status, _ = solve_case(lib, g2, buf2, "bfs", cfg, "bfs-heap-fallback")
    assert status == STATUS_FALLBACK

    # Out route cap too small -> FALLBACK.
    g3 = Graph(5, 1, diagonal=False)
    buf3 = Buffers(g3, stride=16, out_route_cap=3)
    cfg = make_cfg(buf3, 0, 4, stamp=1)
    status, _ = solve_case(lib, g3, buf3, "astar", cfg, "astar-route-cap")
    assert status == STATUS_FALLBACK
    cfg = make_cfg(buf3, 0, -1, stamp=2, bfs_pick_seed=0)
    status, _ = solve_case(lib, g3, buf3, "bfs", cfg, "bfs-route-cap")
    # BFS seed 0 picks start (visited[0]), whose route fits; force a later pick.
    assert status == STATUS_PATH
    cfg = make_cfg(buf3, 0, -1, stamp=3, bfs_pick_seed=4)
    status, _ = solve_case(lib, g3, buf3, "bfs", cfg, "bfs-route-cap-far")
    assert status == STATUS_FALLBACK

    # Visited cap too small -> BFS FALLBACK.
    g4 = Graph(10, 1, diagonal=False)
    buf4 = Buffers(g4, stride=16)
    cfg = make_cfg(buf4, 0, -1, stamp=1, node_limit=10, visited_cap=3)
    status, _ = solve_case(lib, g4, buf4, "bfs", cfg, "bfs-visited-cap")
    assert status == STATUS_FALLBACK


def test_bad_indices(lib):
    g = Graph(4, 1, diagonal=False)
    buf = Buffers(g, stride=16)

    def snapshot_inputs():
        return (list(buf.neighbor_count), list(buf.neighbors))

    def restore():
        nc, nb = original
        for i, v in enumerate(nc):
            buf.neighbor_count[i] = v
        for i, v in enumerate(nb):
            buf.neighbors[i] = v

    original = snapshot_inputs()

    def check_bad(solver, validate, expect, stamp, label):
        before = list(buf.out_counts)
        cfg = make_cfg(buf, 0, 3 if solver == "astar" else -1, stamp=stamp,
                       solve_flags=validate)
        rc = call_solver(lib, buf, cfg, solver)
        assert rc == expect, (label, rc, expect)
        assert list(buf.out_counts) == before, (label, "mutated out_counts")

    # neighbor_count == -1 at start node.
    buf.neighbor_count[0] = -1
    for solver in ("astar", "bfs"):
        for validate, expect in ((1, STATUS_INVALID_ARGS), (0, STATUS_FALLBACK)):
            check_bad(solver, validate, expect, 1, f"bad-nbcount-{solver}-{validate}")
    restore()

    # neighbor_count > stride.
    buf.neighbor_count[0] = 17
    for solver in ("astar", "bfs"):
        for validate, expect in ((1, STATUS_INVALID_ARGS), (0, STATUS_FALLBACK)):
            check_bad(solver, validate, expect, 2, f"bad-nbcount-hi-{solver}-{validate}")
    restore()

    # Neighbor id out of range: -1 and node_count.
    for bad in (-1, 4, 999):
        buf.neighbors[0] = bad  # row 0, first neighbor of node 0 is node 1
        for solver in ("astar", "bfs"):
            for validate, expect in ((1, STATUS_INVALID_ARGS), (0, STATUS_FALLBACK)):
                check_bad(solver, validate, expect, 3, f"bad-nbid-{bad}-{solver}-{validate}")
        restore()

    # Bad data on a node that is never expanded does not matter.
    buf.neighbor_count[3] = -1
    cfg = make_cfg(buf, 0, 1, stamp=4)
    status, _ = solve_case(lib, g, buf, "astar", cfg, "bad-unexpanded-node")
    assert status == STATUS_PATH
    restore()


def test_validation_zero_mutation(lib):
    g = Graph(5, 5, diagonal=False)
    buf = Buffers(g, stride=16)
    base_cfg = make_cfg(buf, 0, 24, stamp=1, node_limit=512)
    snap = buf.snapshot()

    def assert_unchanged(label):
        now = buf.snapshot()
        assert now == snap, f"validation failure mutated buffers: {label}"

    # Null args pointer.
    assert lib.path_core_solve_astar(None) == STATUS_INVALID_ARGS
    assert lib.path_core_solve_bfs(None) == STATUS_INVALID_ARGS
    assert_unchanged("null-args")

    # Each required pointer nulled individually.
    for ptr_field in REQUIRED_PTR_FIELDS:
        args = buf.build_args(base_cfg)
        setattr(args, ptr_field, 0)
        rc = lib.path_core_solve_astar(ctypes.byref(args))
        assert rc == STATUS_INVALID_ARGS, (ptr_field, rc)
        assert_unchanged(f"astar-null-{ptr_field}")

    for ptr_field in REQUIRED_PTR_FIELDS + ["visited_ptr"]:
        args = buf.build_args(base_cfg)
        setattr(args, ptr_field, 0)
        rc = lib.path_core_solve_bfs(ctypes.byref(args))
        assert rc == STATUS_INVALID_ARGS, (ptr_field, rc)
        assert_unchanged(f"bfs-null-{ptr_field}")

    # BFS visited_cap == 0 is invalid even with a non-null visited pointer.
    args = buf.build_args(base_cfg)
    args.visited_cap = 0
    assert lib.path_core_solve_bfs(ctypes.byref(args)) == STATUS_INVALID_ARGS
    assert_unchanged("bfs-visited-cap-0")

    # Scalar header violations (shared and A*-specific).
    shared_bad = [
        ("node_count", 0),
        ("neighbor_stride", 0),
        ("heap_cap", 0),
        ("out_route_cap", 0),
        ("current_stamp", 0),
        ("current_stamp", -1),
        ("current_stamp", -12345),
        ("start_node", -1),
        ("start_node", 25),
        ("start_node", 999),
    ]
    for field, value in shared_bad:
        for solver in ("astar", "bfs"):
            args = buf.build_args(base_cfg)
            setattr(args, field, value)
            call = lib.path_core_solve_astar if solver == "astar" else lib.path_core_solve_bfs
            rc = call(ctypes.byref(args))
            assert rc == STATUS_INVALID_ARGS, (solver, field, value, rc)
            assert_unchanged(f"{solver}-{field}-{value}")

    for value in (-1, 25, 999):
        args = buf.build_args(base_cfg)
        args.end_node = value
        rc = lib.path_core_solve_astar(ctypes.byref(args))
        assert rc == STATUS_INVALID_ARGS, ("astar-end_node", value, rc)
        assert_unchanged(f"astar-end_node-{value}")


def test_stamp_reuse(lib):
    g = Graph(8, 8, diagonal=False)
    for y in range(1, 8):
        if y != 4:
            g.flags[g.id(3, y)] = FLAG_INVALID
    g.flags[g.id(5, 2)] = FLAG_DOOR
    g.mask[g.id(5, 2)] = 1

    buf = Buffers(g, stride=16)
    fresh = Buffers(g, stride=16)

    queries = [
        (g.id(0, 0), g.id(7, 7), None),
        (g.id(0, 7), g.id(7, 0), None),
        (g.id(2, 4), g.id(6, 4), None),
        (g.id(4, 0), g.id(4, 7), None),
        (g.id(1, 1), g.id(1, 1), None),
    ]
    stamp = 1
    fresh_stamp = 1
    for qi, (start, end, _) in enumerate(queries):
        req_flags = REQ_INTERACT if qi % 2 == 0 else 0
        cfg = make_cfg(buf, start, end, stamp=stamp,
                       req_layer=1, req_flags=req_flags, node_limit=256)
        status, _ = solve_case(lib, g, buf, "astar", cfg, f"reuse-astar-{qi}")
        assert status in (STATUS_PATH, STATUS_NO_PATH)

        fresh_cfg = make_cfg(fresh, start, end, stamp=fresh_stamp,
                             req_layer=1, req_flags=req_flags, node_limit=256)
        fresh_stamp += 1
        fstatus = call_solver(lib, fresh, fresh_cfg, "astar")
        assert status == fstatus
        assert list(buf.out_counts) == list(fresh.out_counts)

        stamp += 1
        bcfg = make_cfg(buf, start, end, stamp=stamp, req_layer=1,
                        req_flags=req_flags, node_limit=40, bfs_pick_seed=qi * 3)
        bstatus, _ = solve_case(lib, g, buf, "bfs", bcfg, f"reuse-bfs-{qi}")
        assert bstatus == STATUS_PATH
        bfresh_cfg = make_cfg(fresh, start, end, stamp=fresh_stamp,
                              req_layer=1, req_flags=req_flags, node_limit=40,
                              bfs_pick_seed=qi * 3)
        fresh_stamp += 1
        bfstatus = call_solver(lib, fresh, bfresh_cfg, "bfs")
        assert bstatus == bfstatus
        assert list(buf.out_counts) == list(fresh.out_counts)
        stamp += 1

    # Explicit stale data from a previous stamp must be ignored when stamp advances.
    stale_buf = Buffers(g, stride=16)
    for i in range(g.n):
        stale_buf.stamp[i] = 77
        stale_buf.g_score[i] = 0.001
        stale_buf.came_from[i] = 0
    cfg = make_cfg(stale_buf, g.id(0, 0), g.id(7, 7), stamp=78,
                   req_layer=1, req_flags=REQ_INTERACT, node_limit=256)
    status, _ = solve_case(lib, g, stale_buf, "astar", cfg, "stale-astar")
    assert status == STATUS_PATH
    used_stamps = set(stale_buf.stamp)
    assert used_stamps <= {77, 78}
    assert stale_buf.stamp[g.id(0, 0)] == 78
    cfg = make_cfg(stale_buf, g.id(0, 0), g.id(7, 7), stamp=79,
                   req_layer=1, req_flags=REQ_INTERACT, node_limit=40)
    status, _ = solve_case(lib, g, stale_buf, "bfs", cfg, "stale-bfs")
    assert status == STATUS_PATH
    assert set(stale_buf.stamp) <= {77, 78, 79}


def build_stress_graph():
    g = Graph(10, 10, diagonal=False)
    # Walls and doors to exercise skips and cost modifiers.
    for i in range(1, 9):
        if i not in (2, 6):
            g.flags[g.id(4, i)] = FLAG_INVALID
    g.flags[g.id(4, 2)] = FLAG_DOOR | FLAG_ACCESS
    g.mask[g.id(4, 2)] = 1
    g.flags[g.id(4, 6)] = FLAG_DOOR
    g.mask[g.id(4, 6)] = 1
    g.flags[g.id(7, 5)] = FLAG_CLIMB
    g.mask[g.id(7, 5)] = 1
    g.mask[1] = 1
    g.flags[1] = 0
    g.damage[1] = f32(150.0)  # damaged wall/smashable node
    g.damage[8] = f32(25.0)
    g.mask[8] = 1
    return g


def test_concurrency(lib):
    g = build_stress_graph()
    stride = 16
    heap_cap = 1024
    visited_cap = g.n
    route_cap = g.n
    cap_template = Buffers(g, stride=stride, heap_cap=heap_cap,
                           visited_cap=visited_cap, out_route_cap=route_cap)
    n = g.n

    specs = []
    for tid in range(8):
        tspecs = []
        for it in range(200):
            start = (tid * 17 + it * 31) % n
            end = (tid * 53 + it * 97) % n
            req_flags = (0, REQ_INTERACT, REQ_PRYING | REQ_INTERACT,
                         REQ_SMASHING | REQ_INTERACT, REQ_CLIMBING)[(tid + it) % 5]
            req_layer = 1 if (it % 3) != 0 else 0
            node_limit = 512 if (it % 11) != 0 else 24
            distance_sq = 0.0
            end_x = f32(0.0)
            end_y = f32(0.0)
            if it % 7 == 0:
                end_x = f32((end % 10) + 0.5)
                end_y = f32((end // 10) + 0.5)
                distance_sq = f32(4.0)
            cfg_a = make_cfg(
                cap_template, start, end, stamp=2 * it + 1,
                node_limit=node_limit, req_layer=req_layer, req_flags=req_flags,
                end_x=end_x, end_y=end_y, distance_sq=distance_sq, solve_flags=1,
            )
            cfg_b = make_cfg(
                cap_template, start, end, stamp=2 * it + 2,
                node_limit=min(512, 40 + (it % 40)), req_layer=req_layer,
                req_flags=req_flags, bfs_pick_seed=(tid * 7 + it * 13) % 97,
                solve_flags=1,
            )
            exp_a = ref_astar(g, cfg_a)
            exp_b = ref_bfs(g, cfg_b)
            tspecs.append((cfg_a, exp_a, cfg_b, exp_b))
        specs.append(tspecs)

    has_enter = hasattr(lib, "blood_thread_enter") and hasattr(lib, "blood_thread_leave")

    def run_phase(validate_flag, enter_rt):
        errors = []

        def worker(tid):
            try:
                if enter_rt and has_enter:
                    lib.blood_thread_enter()
                try:
                    buf = Buffers(g, stride=stride, heap_cap=heap_cap,
                                  visited_cap=visited_cap, out_route_cap=route_cap)
                    for it, (cfg_a, exp_a, cfg_b, exp_b) in enumerate(specs[tid]):
                        cfg_a = dict(cfg_a)
                        cfg_b = dict(cfg_b)
                        cfg_a["solve_flags"] = validate_flag
                        cfg_b["solve_flags"] = validate_flag

                        before = list(buf.out_counts)
                        rc = call_solver(lib, buf, cfg_a, "astar")
                        if rc != exp_a[0]:
                            raise AssertionError(
                                f"tid={tid} it={it} astar status {rc} != {exp_a[0]}")
                        if rc in (STATUS_PATH, STATUS_NO_PATH):
                            counts = tuple(int(x) for x in buf.out_counts)
                            if counts != exp_a[1]:
                                raise AssertionError(
                                    f"tid={tid} it={it} astar counts {counts} != {exp_a[1]}")
                            if rc == STATUS_PATH:
                                route = [int(x) for x in buf.out_route[:counts[0]]]
                                if route != exp_a[2]:
                                    raise AssertionError(
                                        f"tid={tid} it={it} astar route mismatch")
                        else:
                            if list(buf.out_counts) != before:
                                raise AssertionError(
                                    f"tid={tid} it={it} astar fallback mutated counts")

                        before = list(buf.out_counts)
                        rc = call_solver(lib, buf, cfg_b, "bfs")
                        if rc != exp_b[0]:
                            raise AssertionError(
                                f"tid={tid} it={it} bfs status {rc} != {exp_b[0]}")
                        if rc in (STATUS_PATH, STATUS_NO_PATH):
                            counts = tuple(int(x) for x in buf.out_counts)
                            if counts != exp_b[1]:
                                raise AssertionError(
                                    f"tid={tid} it={it} bfs counts {counts} != {exp_b[1]}")
                            if rc == STATUS_PATH:
                                route = [int(x) for x in buf.out_route[:counts[0]]]
                                if route != exp_b[2]:
                                    raise AssertionError(
                                        f"tid={tid} it={it} bfs route mismatch")
                        else:
                            if list(buf.out_counts) != before:
                                raise AssertionError(
                                    f"tid={tid} it={it} bfs fallback mutated counts")
                finally:
                    if enter_rt and has_enter:
                        lib.blood_thread_leave()
            except Exception as ex:  # pragma: no cover - surfaced by assert below
                errors.append(ex)

        threads = [threading.Thread(target=worker, args=(tid,)) for tid in range(8)]
        for t in threads:
            t.start()
        for t in threads:
            t.join()
        assert not errors, f"concurrency errors (validate={validate_flag}, enter={enter_rt}): {errors[:3]}"

    for validate_flag in (0, 1):
        for enter_rt in (False, True):
            run_phase(validate_flag, enter_rt)


def build_bench_graph():
    width = 142
    height = 142
    total = 20000
    g = Graph(width, height, diagonal=True)
    g.n = total
    g.cx = g.cx[:total]
    g.cy = g.cy[:total]
    g.flags = g.flags[:total]
    g.layer = g.layer[:total]
    g.mask = g.mask[:total]
    g.damage = g.damage[:total]
    adj = []
    for i in range(total):
        adj.append([nb for nb in g.adj[i] if nb < total])
    g.adj = adj

    for i in range(total):
        x = i % width
        y = i // width
        # Vertical walls every 16 columns with openings every 10 rows.
        if (x % 16) == 8:
            if (y % 10) == 0:
                g.flags[i] = FLAG_DOOR
                g.mask[i] = 1
            else:
                g.flags[i] = FLAG_INVALID
        # Horizontal walls every 20 rows with openings every 12 columns.
        elif (y % 20) == 10:
            if (x % 12) == 0:
                g.flags[i] = FLAG_DOOR | FLAG_ACCESS
                g.mask[i] = 1
            else:
                g.flags[i] = FLAG_INVALID
    return g


def test_microbenchmark(lib):
    g = build_bench_graph()
    width = 142
    total = g.n
    stride = 8
    heap_cap = 8192
    visited_cap = total
    route_cap = 4096
    buf = Buffers(g, stride=stride, heap_cap=heap_cap,
                  visited_cap=visited_cap, out_route_cap=route_cap)
    req_flags = REQ_INTERACT | REQ_PRYING
    req_layer = 1

    target_pairs = 300
    pairs = []
    stamp = 1
    attempts = 0
    while len(pairs) < target_pairs and attempts < 6000:
        offset_index = attempts
        attempts += 1
        sx = (offset_index * 37) % (width - 4) + 2
        sy = (offset_index * 53) % (130) + 2
        dx = 4 + (offset_index * 11) % 28
        dy = 4 + (offset_index * 7) % 24
        tx = sx + dx
        ty = sy + dy
        if tx >= width or ty >= 140:
            continue
        s = sy * width + sx
        t = ty * width + tx
        if s >= total or t >= total:
            continue
        if (g.flags[s] & (FLAG_INVALID | NATIVE_FLAG_SENTINELS)) != 0:
            continue
        if (g.flags[t] & (FLAG_INVALID | NATIVE_FLAG_SENTINELS)) != 0:
            continue
        cfg = make_cfg(buf, s, t, stamp=stamp, node_limit=512,
                       req_layer=req_layer, req_flags=req_flags)
        stamp += 1
        rc = call_solver(lib, buf, cfg, "astar")
        if rc == STATUS_PATH:
            pairs.append((s, t))
    assert len(pairs) >= 100, f"only found {len(pairs)} valid benchmark pairs"

    # Warmup both solvers.
    for i in range(50):
        s, t = pairs[i % len(pairs)]
        cfg = make_cfg(buf, s, t, stamp=stamp, node_limit=512,
                       req_layer=req_layer, req_flags=req_flags)
        stamp += 1
        call_solver(lib, buf, cfg, "astar")
        bcfg = make_cfg(buf, s, -1, stamp=stamp, node_limit=512,
                        req_layer=req_layer, req_flags=req_flags,
                        bfs_pick_seed=i)
        stamp += 1
        call_solver(lib, buf, bcfg, "bfs")

    iters = 400

    def measure(solver):
        nonlocal stamp
        times_us = []
        path_count = 0
        for i in range(iters):
            s, t = pairs[i % len(pairs)]
            if solver == "astar":
                cfg = make_cfg(buf, s, t, stamp=stamp, node_limit=512,
                               req_layer=req_layer, req_flags=req_flags)
            else:
                cfg = make_cfg(buf, s, -1, stamp=stamp, node_limit=512,
                               req_layer=req_layer, req_flags=req_flags,
                               bfs_pick_seed=i * 17)
            stamp += 1
            args = buf.build_args(cfg)
            byref = ctypes.byref(args)
            call = lib.path_core_solve_astar if solver == "astar" else lib.path_core_solve_bfs
            t0 = time.perf_counter_ns()
            rc = call(byref)
            t1 = time.perf_counter_ns()
            assert rc in (STATUS_PATH, STATUS_NO_PATH), (solver, i, rc)
            if rc == STATUS_PATH:
                path_count += 1
            times_us.append((t1 - t0) / 1000.0)
        times_us.sort()
        mean = sum(times_us) / len(times_us)

        def pct(p):
            idx = min(len(times_us) - 1, int(math.ceil(p / 100.0 * len(times_us))) - 1)
            return times_us[idx]

        return mean, pct(50), pct(95), pct(99), path_count

    a_mean, a_p50, a_p95, a_p99, a_paths = measure("astar")
    b_mean, b_p50, b_p95, b_p99, b_paths = measure("bfs")
    print(f"microbenchmark: nodes={total} layout=142x142(cropped) pairs={len(pairs)} "
          f"iters={iters} req_flags={req_flags}")
    print(f"  A* : paths={a_paths}/{iters} mean={a_mean:.2f} us/path "
          f"p50={a_p50:.2f} us p95={a_p95:.2f} us p99={a_p99:.2f} us")
    print(f"  BFS: paths={b_paths}/{iters} mean={b_mean:.2f} us/path "
          f"p50={b_p50:.2f} us p95={b_p95:.2f} us p99={b_p99:.2f} us")


def main():
    lib_path = sys.argv[1]
    lib = ctypes.CDLL(lib_path)
    # CI builds prefix the runtime symbols. Standalone builds use Blood's defaults.
    if hasattr(lib, "path_core_thread_enter"):
        lib.blood_thread_enter = lib.path_core_thread_enter
        lib.blood_thread_leave = lib.path_core_thread_leave
    lib.blood_thread_enter.restype = ctypes.c_int32
    lib.blood_thread_leave.restype = None
    lib.path_core_abi_version.argtypes = []
    lib.path_core_abi_version.restype = ctypes.c_uint32
    lib.path_core_solve_astar.argtypes = [ctypes.c_void_p]
    lib.path_core_solve_astar.restype = ctypes.c_int32
    lib.path_core_solve_bfs.argtypes = [ctypes.c_void_p]
    lib.path_core_solve_bfs.restype = ctypes.c_int32
    if hasattr(lib, "blood_thread_enter"):
        lib.blood_thread_enter.argtypes = []
        lib.blood_thread_enter.restype = ctypes.c_int32
        lib.blood_thread_leave.argtypes = []
        lib.blood_thread_leave.restype = None

    test_abi_layout(lib, lib_path)
    print("ok: ABI 1, RawPathArgs size 200 bytes / align 8, header signatures match")
    test_open_grid(lib)
    print("ok: open grid A*/BFS parity, route connectivity, BFS pick, validate=0/1")
    test_walls_and_invalid(lib)
    print("ok: walls, invalid start/end, neighbor skip, NO_PATH counts")
    test_space_doors_smashing_climb(lib)
    print("ok: space, doors (Interact/Prying), smashing damage, climbing parity")
    test_distance_arrival(lib)
    print("ok: distance arrival threshold and disabled distance")
    test_revisit_and_ties(lib)
    print("ok: equal priorities, BFS visit order and cheaper paths to discovered nodes")
    test_node_limit(lib)
    print("ok: node_limit -> NO_PATH (A*) / partial route (BFS)")
    test_sentinels_and_fallbacks(lib)
    print("ok: sentinel flags, heap/visited/route cap -> FALLBACK")
    test_bad_indices(lib)
    print("ok: bad neighbor counts/ids -> INVALID_ARGS (validate=1) / FALLBACK (validate=0)")
    test_validation_zero_mutation(lib)
    print("ok: invalid args rejected with zero mutations on all buffers")
    test_stamp_reuse(lib)
    print("ok: stamp reuse across repeated calls and stale data ignored")
    test_concurrency(lib)
    print("ok: concurrency 8x200x4 (validate=0/1, thread enter=False/True)")
    test_microbenchmark(lib)
    print("path_stress.py: ALL OK")


if __name__ == "__main__":
    main()
