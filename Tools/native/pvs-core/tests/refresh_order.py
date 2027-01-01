# SPDX-License-Identifier: AGPL-3.0-or-later
"""Check sensitivity to a repeating branch pattern separately from rotating 40 views."""
from compare_direct import c, planner, random, scene, statistics, struct, sys, time

plans = [planner(path) for path in sys.argv[1:]]
scene.N = 65536
scene.CHUNKS = scene.N // scene.CHUNK_ENTITIES
meta = c.create_string_buffer(scene.build_meta())
for i in range(scene.N):
    struct.pack_into("<I", meta, i * 16 + 4, 100 if i % 50 == 0 else 99)
raw, _ = scene.build_chunks()
chunks = c.create_string_buffer(raw)
session = dict(scene.session_inputs(4), new_limit=50, enter_limit=200,
               chunk_inputs=[(i, 1.0) for i in range(50)])
packet = scene.build_pack([session])
capacity = 4 + (8 + 16 * scene.N)
out = c.create_string_buffer(capacity + 2)
rng = random.Random(0x505653)
orders = []
for index in range(40):
    order = list(range(scene.N))
    rng.shuffle(order)
    orders.append((c.c_uint32 * len(order))(*order))

def run(pct):
    history = b"".join(struct.pack("<IIII", 0, 0, 0, 0) if i % 100 < pct and i > 50 else
                       struct.pack("<IIII", 99, 0, 99, 0) for i in range(scene.N))
    datas = [c.create_string_buffer(history) for _ in orders]
    pointers = [(c.c_void_p * 1)(c.addressof(d)) for d in datas]
    args = [(meta, scene.N, ptr, chunks, scene.CHUNKS, ids, scene.N, packet, len(packet), c.byref(out, 1), capacity)
            for ptr, ids in zip(pointers, orders)]
    for sample in args:
        result = []
        for fn in plans:
            size = fn(*sample)
            assert 0 < size < capacity
            result.append(out[1:1 + size])
        assert result[0] == result[1]
    for mode in ("fixed", "rotating"):
        pairs = []
        for i in range(40):
            initial = i % 2
            data = args[i:] + args[:i] if mode == "rotating" else [args[i]] * len(args)
            vals = [[], []]
            for index in (initial, 1-initial, 1-initial, initial) * 3:
                fn = plans[index]
                for sample in data:
                    fn(*sample)
                start = time.thread_time_ns()
                for sample in data:
                    fn(*sample)
                vals[index].append((time.thread_time_ns() - start) / len(data) / 1000)
            a, b = map(statistics.median, vals)
            pairs.append((a, b, (b / a - 1) * 100))
        a, b, delta = zip(*pairs)
        low, high = statistics.quantiles(delta, n=10)[::8]
        print(f"EntryMix {pct:3} {mode:8} {statistics.median(a):.2f} -> {statistics.median(b):.2f} "
              f"median={statistics.median(delta):+.2f}% p10={low:+.2f}% p90={high:+.2f}% "
              f"wins={sum(x < 0 for x in delta)}/{len(delta)} worst={max(delta):+.2f}%")

for pct in (0, 1, 5, 20, 50, 75, 100):
    run(pct)
