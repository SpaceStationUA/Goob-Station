# path_core (Blood)

Нативне ядро пошуку шляхів для NPC-тріади (`PathfindingSystem`, Фаза 2A/2B, `ABI_VERSION = 1`, Blood `0.0.23`).

## Поточний стан (ABI 1, 2026-12-25, Blood 0.0.23)

`path_core` реалізує інтеграцію з `Content.Server/NPC/Pathfinding/` через `path.native`:
`0` — незмінний C# baseline (типовий режим), `1` — baseline з shadow-перевіркою нативного ядра,
`2` — Blood native cutover (без `StartSearch()` на швидкому шляху), `3` — чистий C# SoA-контроль.
Усі зміни 100% server-only: без `unsafe`-блоків у C# (усі нативні буфери піняться через
`GCHandle` з коректним `Dispose`) і без правок у `RobustToolbox/`, `Content.Shared/`,
`Content.Client/`, `Content.Server/Content.Server.csproj`, `NPCSteeringSystem*`, `HTNSystem*`,
`Tools/native/*` (крім самого `Tools/native/path-core/`) та інших нативних пакетів.

Склад пакета (`Tools/native/path-core/`):
- `package.blood` — маніфест Blood-пакета (`name: "path_core"`, `version: "0.1.0"`,
  `ffi: Ffi { symbols: ["path_core_*"] }`).
- `abi.blood` — контракт C ABI (`ABI_VERSION = 1`), статуси, константи
  `PathfindingBreadcrumbFlag` / `PathFlags` / sentinels, `SOLVE_FLAG_VALIDATE_INDICES`,
  `RawPathArgs` (200 байт, align 8: 16 × `u64` вказівників + 18 × 4-байтових скалярів) та
  `path_core_abi_version()`.
- `solver.blood` — `astar_impl` і `bfs_impl`, бінарна min-heap, `octile_distance`,
  `tile_modifier` / `tile_cost`, валідація заголовка, реконструкція маршруту та stamp-based
  O(1) очищення.
- `export.blood` — експортовані C ABI символи `path_core_solve_astar` і `path_core_solve_bfs`
  (`Option<std.ffi.Ptr<RawPathArgs>>`, тому C бачить `const path_core_RawPathArgs *args`;
  `NULL` повертає `STATUS_INVALID_ARGS` замість trap).
- `solver_tests.blood` — модульні тести Blood (`blood test --release`: `4/4 passed`).
- `tests/path_stress.py` — ABI/layout-перевірки, Python-паритет, zero-mutation валідація,
  fallback-шляхи, stamp reuse, конкурентність та 20k-node мікробенчмарк.
- Скомпільовані артефакти (gitignored): `libpath_core.dylib`, `path_core.h`.

## C#-інтеграція (`Content.Server/NPC/Pathfinding/`)

- `PathfindingNativeCVars.cs` — `path.native` (`0|1|2|3`, default `0`) і `path.native_lib`
  (також підтримується env `PATH_CORE_LIB`).
- `PathfindingNativeGraph.cs` — `PathNativeConstants` (`NeighborStride=16`, `NodeLimit=512`,
  `HeapCap=8256`, `VisitedCap=576`, `OutRouteCap=528`), `RawPathArgs`, `PathSolveParams`,
  `GridNativeGraph` (SoA-масив pinned через `GCHandle`, вільні id через `Stack<int>`) та
  per-thread `PathNativeScratch` (`ThreadLocal(trackAllValues: true)`, звільняється у `Shutdown`).
- `PathfindingSoASolver.cs` — C# SoA-контроль (`path.native = 3`), що повторює `solver.blood`.
- `PathfindingSystem.Native.cs` — завантаження бібліотеки й перевірка ABI, режими `0|1|2|3`,
  shadow-перевірки, лічильники, `EnsureNativeGraphsReady()`, побудова/синхронізація/dispose
  графів, fallback на C# baseline із `NativeFallbacks++`.
- Хуки: `PathPoly.cs` (`NativeNodeId`), `GridPathfindingComponent.cs` (`NativeGraph`),
  `GridPathfindingChunk.cs` (`DirtyTileMask`, `DamageDirtyMask`), `PathfindingSystem.cs`
  (ініціалізація/вихід і диспетчеризація запитів), `PathfindingSystem.Grid.cs` (lazy build
  графа, однопотокова синхронізація до/після `ClearOldPolys`/`BuildNavmesh`, in-place
  `DamageDirtyMask`, очищення на `ComponentShutdown`).
- Бенчмарк `Content.Benchmarks/NpcQuickBench.cs` — режим `PATH_COMPARE=1` (порівняння
  `0, 3, 2, 1` на одному процесі; reflection-проба внутрішніх лічильників).
- Тести `Content.IntegrationTests/Tests/_Pirate/PathfindingNativeParityTest.cs` — ABI/layout,
  паритет режимів на стінах/дверях/довгих A*/BFS, інкрементальне оновлення графа,
  graceful fallback (відсутня бібліотека + sentinel), перемикання режимів `0→2→0→3→1`.

> **Увага щодо Linux:** на цьому macOS-хості немає Ubuntu 22.04 sysroot, тому Linux-бібліотека
> `libpath_core.so` наразі **не зібрана**. Перед увімкненням `path.native = 2` (або `1`) на
> Linux її потрібно зібрати крос-компіляцією з Ubuntu 22.04 sysroot (див. розділ нижче). Без
> бібліотеки сервер працює на C# baseline (`path.native = 0`, або автоматичний fallback).

## C ABI

```c
uint32_t path_core_abi_version(void);                      // == 1
int32_t path_core_solve_astar(const path_core_RawPathArgs *args);
int32_t path_core_solve_bfs(const path_core_RawPathArgs *args);
```

`RawPathArgs` (200 байт, align 8):
- Вказівники (`u64`, 16): `center_x`, `center_y`, `node_flags`, `node_layer`, `node_mask`,
  `node_damage`, `neighbor_count`, `neighbors` (`node_count * neighbor_stride`, row-major),
  `stamp`, `g_score`, `came_from`, `heap_f`, `heap_node`, `visited`, `out_route`,
  `out_counts` (`[route_len, expanded_count, visited_count, chosen_target_node]`).
- Скаляри (по 4 байти, 18): `node_count`, `neighbor_stride`, `heap_cap`, `visited_cap`,
  `out_route_cap`, `start_node`, `end_node`, `current_stamp`, `node_limit`, `req_layer`,
  `req_mask`, `req_flags`, `end_x`, `end_y`, `distance_sq`, `bfs_pick_seed`, `solve_flags`,
  `_pad0`.

Статуси:
- `STATUS_PATH = 0` — маршрут записано в `out_route`, лічильники `[route_len, expanded, 0, target]`.
- `STATUS_NO_PATH = 1` — лічильники `[0, expanded, 0, -1]`.
- `STATUS_FALLBACK = 2` — спрацював overflow/cross-grid sentinel або перевищено heap/visited/route
  cap; викликач повертається на C# baseline (`out_counts` не змінюється).
- `STATUS_INVALID_ARGS = -1` — нульовий вказівник, невалідні лічильники/індекси/stride/stamp або
  погані індекси сусідів при `SOLVE_FLAG_VALIDATE_INDICES`; гарантуються **нульові записи** в
  output/scratch-буфери.

Прапорці:
- `PathfindingBreadcrumbFlag` (`u16`): `FLAG_INVALID = 1`, `FLAG_SPACE = 2`, `FLAG_DOOR = 4`,
  `FLAG_ACCESS = 8`, `FLAG_CLIMB = 16`.
- Нативні sentinel-біти (`u16`): `NATIVE_FLAG_OVERFLOW = 16384`, `NATIVE_FLAG_CROSS_GRID = 32768`.
- `PathFlags` (`u32`): `REQ_ACCESS = 1`, `REQ_PRYING = 2`, `REQ_SMASHING = 4`,
  `REQ_CLIMBING = 8`, `REQ_INTERACT = 16`, `REQ_BLOB = 32`.
- `solve_flags`: `SOLVE_FLAG_VALIDATE_INDICES = 1`; без нього некоректні `neighbor_count`/ID
  сусідів повертають `STATUS_FALLBACK` замість `STATUS_INVALID_ARGS`.

## Швидкість (same-process `PATH_COMPARE=1`, фінальний білд, 2026-12-25)

`NpcQuickBench`, Release, macOS M1 Pro, `delta`, `warmup=40, iters=120, dt=0.05s, seed=42`,
`PATH_COMPARE=1`, `libpath_core.dylib` (`--release --opt 3`). Час у мікросекундах (`us`),
алокації в байтах на тік (`B/t`).

### Scenario A (~250 active HTN NPCs, ~15 steering)

| Режим | mean | p50 | p95 | p99 | max | us/path | alloc B/t | path/noPath |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| `0` C# opt baseline | 317.1 | 330.1 | 501.5 | 575.7 | 640.1 | 43.2 | 8242 | 880/0 |
| `3` C# SoA control | 125.1 | 124.6 | 208.2 | 307.2 | 320.7 | 17.1 | 3271 | 880/0 |
| `2` Blood native cutover | **58.1** | **56.2** | **85.9** | **123.9** | **172.0** | **7.9** | 3556 | 880/0 |
| `1` Blood shadow | 202.8 | 218.0 | 300.4 | 349.8 | 363.9 | 27.7 | 7580 | 880/0 |

### Scenario C1 (A*/BFS burst, 20 req/tick)

| Режим | mean | p50 | p95 | p99 | max | us/path | alloc B/t | path/noPath |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| `0` C# opt baseline | 1877.3 | 1457.8 | 3686.3 | 5547.8 | 5688.4 | 75.1 | 51592 | 1200/1798* |
| `3` C# SoA control | 538.5 | 490.5 | 860.3 | 1058.4 | 2098.5 | 26.9 | 3774 | 960/1440 |
| `2` Blood native cutover | **292.7** | **276.8** | **421.6** | **498.6** | **723.1** | **14.6** | 3714 | 960/1440 |
| `1` Blood shadow | 1668.4 | 1580.1 | 2371.4 | 2962.6 | 2985.7 | 83.4 | 35425 | 960/1440 |

### Scenario C2 (A*/BFS burst + door churn, 13 dirty chunks / 0.5s)

| Режим | mean | p50 | p95 | p99 | max | us/path | alloc B/t | path/noPath | grid avg/max/alloc |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| `0` C# opt baseline | 1502.3 | 1304.1 | 2919.0 | 3244.8 | 4091.5 | 75.1 | 34305 | 960/1440 | 1628.3/1823.7/22913 |
| `3` C# SoA control | 833.8 | 523.4 | 2360.5 | 3641.7 | 5775.9 | 41.7 | 6154 | 960/1440 | 2077.7/3843.1/23027 |
| `2` Blood native cutover | **541.4** | **335.7** | **1966.7** | **2726.9** | **4182.5** | **27.1** | 6172 | 960/1440 | 1876.3/3364.3/23081 |
| `1` Blood shadow | 1965.6 | 1643.2 | 3409.0 | 4443.4 | 4718.6 | 98.3 | 37542 | 960/1440 | 1603.4/1915.5/22745 |

Shadow-паритет: `checks=5680 mismatches=0 maxCostDiff=0 fallbacks=0`.
Backend counters: mode `2` — `A*=3760 BFS=1920 fallbacks=0`; mode `3` — `A*=3760 BFS=1920 fallbacks=0`.

\* Mode `0` C1 дренує `2998` запитів (`1200/1798`), включно з warmup carry-over
(`75.1 us/path`, проти `62.3 us/path` у standalone Phase 1B).

Ключові прискорення:
- Blood (`mode 2`) проти Fair C# SoA (`mode 3`): **`2.15x`** на A (`125.1 → 58.1 us`),
  **`1.84x`** на C1 (`538.5 → 292.7 us`), **`1.54x`** на C2 (`833.8 → 541.4 us`).
- Blood (`mode 2`) проти Phase 0: **`11.4x`** mean / **`45.2x`** p99 на A
  (`663.3 → 58.1 us`, p99 `5605.3 → 123.9 us`); **`11.3x`** mean / **`-98.4%`** алокацій на C1
  (`3310.8 → 292.7 us`, `238 214 → 3 714 B/t`); **`5.8x`** mean / **`-97.4%`** алокацій на C2
  (`3139.9 → 541.4 us`, `237 192 → 6 172 B/t`).
- Інтеграційні тести: `12/12 passed` (`NPCTest`, `MomentumSteeringTest`,
  `PathfindingNativeParityTest`), `0` errors, `0` нових попереджень, `0` `unsafe`-блоків.

## Phase 2A — standalone перевірка Blood (`--release --opt 3`)

- `blood check`: `ok: check`
- `blood test --release`: `4/4 passed`
- `python3 tests/path_stress.py libpath_core.dylib`: `ALL OK` (ABI 1,
  `sizeof(RawPathArgs) == 200`, align `8`, invalid args zero mutations,
  flags/costs/sentinels/distance/NodeLimit/stamp reuse, `8×200×4` concurrency `validate=0/1`)
- Синтетична сітка 20,000 вузлів (`142×142` cropped, 400 запитів, `req_flags=18`):

| Solver | Paths | mean | p50 | p95 | p99 |
|---|---:|---:|---:|---:|---:|
| A* | 400/400 | 18.52 us/path | 13.58 us | 48.54 us | 58.46 us |
| BFS | 400/400 | 52.05 us/path | 51.79 us | 54.92 us | 60.04 us |

## Команди

```sh
cd Tools/native/path-core

export PATH="$HOME/.blood/bin:$PATH"
export BLOOD_CC=/opt/homebrew/opt/llvm@20/bin/clang # macOS; на Linux не потрібно

blood check
blood test --release
blood build path_core --release --opt 3 --emit cdylib --emit-header path_core.h -o libpath_core.dylib
python3 tests/path_stress.py libpath_core.dylib

# C# інтеграційні тести NPC-тріади
cd ../../..
dotnet build Content.Benchmarks/Content.Benchmarks.csproj -c Release
PATH_CORE_LIB="$PWD/Tools/native/path-core/libpath_core.dylib" \
  dotnet test Content.IntegrationTests/Content.IntegrationTests.csproj -c Release \
  --filter "FullyQualifiedName~NPCTest|FullyQualifiedName~MomentumSteeringTest|FullyQualifiedName~PathfindingNativeParityTest"

# Same-process порівняння режимів 0/3/2/1 (delta | box | saltern)
PATH_COMPARE=1 PATH_CORE_LIB="$PWD/Tools/native/path-core/libpath_core.dylib" \
  dotnet run -c Release --no-build --project Content.Benchmarks -- --quick-npc delta
```

### Збірка Linux x86_64 `.so`

Потрібен Ubuntu 22.04 sysroot (на macOS-хості його немає):

```sh
cat > /tmp/blood-linux-clang.sh <<'SH'
#!/bin/sh
exec /opt/homebrew/opt/llvm@20/bin/clang --sysroot=/path/to/ubuntu2204-sysroot "$@"
SH
chmod +x /tmp/blood-linux-clang.sh

BLOOD_CC=/tmp/blood-linux-clang.sh \
  blood build path_core --release --opt 3 --emit cdylib --emit-header path_core.h \
  --target x86_64-unknown-linux-gnu -o libpath_core.so
```

## Семантика солвера та особливості паритету

- `octile_distance(a,b) = dx + dy + (1.41f32 - 2.0f32) * min(dx, dy)` у f32.
- `tile_modifier` повторює точний порядок гілок `GetTileCost`: `Space` -> 0; колізія
  (`(req_layer & end_mask) != 0 || (req_mask & end_layer) != 0`) -> door interactions/prying,
  smashing damage (`10 + damage / 100`), climb, інакше 0; потім множиться на
  `octile_distance(end_center, start_center)`.
- A* евристика використовує **центр `end_node`** (`end_node`'s `center_x/center_y`), тоді як
  перевірка прибуття за відстанню використовує `end_x/end_y` і `distance_sq` (позиція цілі
  C#-запиту та `Distance * Distance`); `distance_sq <= 0` вимикає перевірку відстані.
- Бінарна min-heap відповідає `PathComparer` min-f сортуванню; A* ключується за `g + h`, BFS — за `g`.
- BFS записує нові stamped-вузли в `visited[]` у порядку виявлення (start першим); обирає
  `visited[bfs_pick_seed % visited_count]`. Для BFS `end_node` ігнорується (включно з
  валідацією та sentinel-перевірками).
- `stamp[] == current_stamp` дає O(1) очищення на пошук; викликач має просувати
  `current_stamp > 0` на кожен пошук. Застарілі `g_score`/`came_from` з інших stamp ігноруються.
- Перевірки invalid/sentinel: невалідний start (або A* end) -> `NO_PATH` з `[0,0,0,-1]`;
  sentinel на start, A* end або будь-якому витягнутому вузлі -> `FALLBACK`; невалідні сусіди
  пропускаються.
- `RawPathArgs` — 200 байт / align 8 (`StructLayout(LayoutKind.Sequential)`; розмір
  перевіряється тестом `Marshal.SizeOf<RawPathArgs>() == 200`). Caller пінить усі масиви,
  використовує свіжий монотонний `current_stamp` (`int32 > 0`) і виділяє `heap_cap` щонайменше
  на `1 + node_limit * neighbor_stride` push-ів у найгіршому випадку.
- `visited_cap > 0` і ненульовий `visited_ptr` обов'язкові для BFS; для A* `visited_ptr = 0` /
  `visited_cap = 0` приймається.
- На `STATUS_FALLBACK` `out_counts` навмисно не змінюється; викликач запускає C#-пошук і
  ігнорує нативні scratch/output-буфери цього запиту.
- `path.native = 0` лишається незмінним baseline; `path.native = 1` виконує baseline і
  shadow-перевіряє нативний результат; `path.native = 2` виконує нативний cutover (ранній
  `Start`/`End` check і fallback на baseline для невласних/невалідних вузлів); `path.native = 3`
  виконує C# SoA-контроль.
- Граф `GridNativeGraph` будується ліниво при першому запиті в ненульовому режимі,
  синхронізується однопотоково (`DamageDirtyMask` для in-place damage, `NATIVE_FLAG_OVERFLOW` /
  `NATIVE_FLAG_CROSS_GRID` як sentinel-и) та звільняється при перемиканні на `path.native = 0`
  або на `Shutdown`.
- Типовий режим: `path.native = 0` (C# baseline).
