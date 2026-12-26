# physics_core (Blood)

Нативне фізичне ядро для `PhysicsSystem` і `EntityLookupSystem` (`ABI_VERSION = 1`, Blood `0.0.23`,
`--release --opt 3`).

## Огляд

`physics_core` містить два L1-щільні багатоядерні кернели:

- `bvh.blood` — 32-байтний плоский DFS pre-order BVH (2 вузли на 64-байтну кеш-лінію L1,
  бітмаски `layer`/`mask`/`TAG_HAS_HARD` прямо у вузлі, 8-bin SAH build, `query_aabb` та
  lock-free multi-core `query_batch` під 6 vCPU).
- `solver.blood` — SoA Box2D island solver (суворий IEEE-754 `f32`, 2-point Murty LCP block
  solver, warm starting, position early-out, sleep і `FinalisePositions`, паралельний прогін
  `[island_start, island_end)`). Сервер викликає ядро з `do_finalise = 0`, щоб не копіювати
  матрицю батьківського об’єкта для кожного тіла. Обидва SoA-режими переводять координати
  в локальні в C# і записують результат лише після перевірки всіх діапазонів.

## Сумісність з офіційним клієнтом Wizard's Den

- Усі CVar (`physics.broadphase_native = 0|1|2|3`, `physics.solver_native = 0|1|2|3`,
  `physics.native_lib` / env `PHYSICS_CORE_LIB`, дефолти `0`), P/Invoke, `GCHandle`-буфери та
  кеші живуть **виключно в `Robust.Server`** (`CVar.SERVERONLY`).
- `0` `unsafe`-блоків у C#.
- **0** змін `public`/`protected` API у `Robust.Shared` (лише `internal` хуки через
  `InternalsVisibleTo("Robust.Server")`).
- Жодних змін `[NetSerializable]`, мережевих повідомлень чи клієнтського prediction.

## Перелік файлів

Blood-пакет (`Tools/native/physics-core/`):
- `.gitignore`
- `package.blood`
- `abi.blood`
- `bvh.blood`
- `solver.blood`
- `export.blood`
- `physics_tests.blood`
- `tests/physics_stress.py`
- `README.md`

`Robust.Server`:
- `Robust.Server/Physics/PhysicsNativeCVars.cs`
- `Robust.Server/Physics/PhysicsNativeLibrary.cs`
- `Robust.Server/Physics/PhysicsNativeBroadphase.cs`
- `Robust.Server/Physics/BroadPhaseSystem.cs`
- `Robust.Server/GameObjects/EntitySystems/PhysicsSystem.cs`
- `Robust.Server/GameObjects/EntitySystems/PhysicsSystem.Native.cs`

Мінімальні `internal` хуки в `Robust.Shared`:
- `Robust.Shared/Physics/IServerNativeBroadphase.cs`
- `Robust.Shared/Physics/B2DynamicTree.cs`
- `Robust.Shared/Physics/Systems/SharedPhysicsSystem.Fixtures.cs`
- `Robust.Shared/Physics/Systems/SharedPhysicsSystem.Island.cs`
- `Robust.Shared/Physics/Systems/SharedPhysicsSystem.Solver.cs`
- `Robust.Shared/Physics/Systems/SharedBroadphaseSystem.cs`
- `Robust.Shared/GameObjects/Systems/EntityLookupSystem.cs`
- `Robust.Shared/GameObjects/Systems/EntityLookupSystem.ComponentQueries.cs`
- `Robust.Shared/GameObjects/Systems/EntityLookup.Queries.cs`

Content:
- `Content.Server/_Pirate/ZLevels/Core/CEZLevelsSystem.Items.cs` (guard на наявність multi-Z мап)

Бенчмарки й тести:
- `Content.Benchmarks/PhysicsQuickBench.cs`
- `Content.Benchmarks/Program.cs`
- `Content.IntegrationTests/Tests/_Pirate/PhysicsNativeParityTest.cs`

## Команди збірки, тестів і бенчмарків

```sh
# Перевірка Blood
cd Tools/native/physics-core && PATH="$HOME/.blood/bin:$PATH" BLOOD_CC=/opt/homebrew/opt/llvm@20/bin/clang blood check .

# Модульні тести Blood (8/8 passed)
blood test . --release

# Збірка macOS cdylib + C header
blood build . --release --opt 3 --emit cdylib --emit-header physics_core.h -o libphysics_core.dylib

# ABI/layout/паритет/конкурентність стрес-тести (ALL PHYSICS STRESS TESTS PASSED)
python3 tests/physics_stress.py libphysics_core.dylib

# C# інтеграційні тести фізики (8/8 passed)
cd ../../..
PHYSICS_CORE_LIB="$PWD/Tools/native/physics-core/libphysics_core.dylib" dotnet test Content.IntegrationTests/Content.IntegrationTests.csproj -c Release --no-build --filter "FullyQualifiedName~PhysicsNativeParityTest|FullyQualifiedName~TestStaticAnchorPrototypes|FullyQualifiedName~TestDeleteThrownItem"

# Same-process порівняння режимів 0/3/2/1
PHYSICS_COMPARE=1 PHYSICS_CORE_LIB="$PWD/Tools/native/physics-core/libphysics_core.dylib" dotnet run --project Content.Benchmarks/Content.Benchmarks.csproj -c Release --no-build -- --quick-physics delta
```

> **Примітка щодо Linux:** на macOS-хості немає Ubuntu 22.04 sysroot, тому
> `libphysics_core.so` наразі **не зібрана**. Потрібна крос-компіляція з Ubuntu 22.04
> sysroot; без `.so` безпечно працюють C# `mode 3` для flat BVH та C# `mode 0` для солвера.

## Верифіковані результати

### Phase 2A — standalone Blood мікробенчмарки

`--release --opt 3`, macOS M1 Pro:

| Бенчмарк | Результат |
|---|---|
| BVH 30k build | `8 145.5 us` |
| BVH single query | `13.522 us/q` |
| BVH 350-query batch | `1t = 847.0 us → 6t = 194.0 us` (`4.37×`) |
| Solver 75 islands / 375 bodies / 124 contacts | `1t = 67.32 us → 6t = 40.38 us` |

### Phase 2B-opt `PHYSICS_COMPARE=1` (останній прогін)

`Content.Benchmarks/PhysicsQuickBench`, Release, macOS M1 Pro, `--quick-physics delta`,
`warmup=40, iters=120, dt=0.05s, seed=42`, `libphysics_core.dylib` (`--release --opt 3`).

#### Isolated `Broadphase.ParallelQuery` (`6t`)

| Режим | mean us | p99 us | speedup vs mode 0 |
|---|---:|---:|---:|
| `0` C# B2DynamicTree baseline | 432.0 | 1093.2 | — |
| `3` C# flat BVH control | 370.7 | 536.2 | **`1.17×`** |
| `2` Blood native BVH | 393.3 | 566.5 | **`1.10×`** |

#### Isolated `Broadphase.ParallelQuery` (`1t`)

| Режим | mean us | speedup vs mode 0 |
|---|---:|---:|
| `0` C# B2DynamicTree baseline | 448.0 | — |
| `3` C# flat BVH control | 383.6 | **`1.17×`** |
| `2` Blood native BVH | 355.0 | **`1.26×`** |

#### Isolated `Solve.ParallelMath` (`6t`)

| Режим | mean us | speedup vs mode 0 |
|---|---:|---:|
| `0` C# baseline job | 172.4 | — |
| `3` C# SoA control | 210.3 | `0.82×` |
| `2` Blood native solver | 242.0 | `0.71×` |

#### Isolated `Solve.ParallelMath` (`1t`)

| Режим | mean us | speedup vs mode 0 |
|---|---:|---:|
| `0` C# baseline job | 174.5 | — |
| `3` C# SoA control | 281.9 | `0.62×` |
| `2` Blood native solver | 333.8 | `0.52×` |

#### Full Tick `20 Hz / 2 substeps / 6t`

| Режим | total mean us | alloc B/t | speedup vs mode 0 |
|---|---:|---:|---:|
| `0` C# B2DynamicTree baseline | 3 455.1 | 11 957 | — |
| `3` C# flat BVH / SoA control | 2 835.1 | 48 427 | `1.22×` |
| `2` Blood native BVH + solver | **2 285.0** | **5 322** | **`1.51×`** |
| `1` shadow parity check | 2 957.5 | 4 343 | `1.17×` |

#### Full Tick `30 Hz / 1 substep / 6t`

| Режим | total mean us | alloc B/t | speedup vs mode 0 |
|---|---:|---:|---:|
| `0` C# B2DynamicTree baseline | **970.2** | **847** | — |
| `3` C# flat BVH / SoA control | 1 007.1 | 55 405 | `0.96×` |
| `2` Blood native BVH + solver | 1 026.7 | 10 340 | `0.95×` |
| `1` shadow parity check | 1 229.3 | 2 241 | `0.79×` |

#### Scenario B `EntityLookup (100 q/t)`

| Категорія | mode 0 us | mode 3 us | mode 2 us | mode 1 us |
|---|---:|---:|---:|---:|
| Untyped `0.6m` `Dynamic/Static/Approx` | 103.8 | 57.5 | 63.2 | 152.6 |
| Faction `8m` `Uncontained` | 429.2 | 255.8 | 257.9 | 273.2 |
| Edible `8m All` | 1 671.2 | 924.0 | 939.3 | 2 153.5 |
| **Combined** | **2 204.2** | **1 237.3** (`1.78×`) | **1 260.4** (`1.75×`) | 2 579.3 |

Хіти однакові в усіх режимах: `18 960 / 5 640 / 54 480`, алокації Combined `3 200 B/t`.

### Shadow parity proof

- Broadphase: **`186 025`** перевірок (`111 700` @ 20 Hz + `48 325` @ 30 Hz + `26 000`
  Scenario B), **`0` mismatches**.
- Solver: **`35 655`** островів (`25 069` @ 20 Hz + `10 586` @ 30 Hz), **`0` mismatches**
  (`MaxPosDiff=7.451E-009`, `MaxAngleDiff=1.192E-007`, `MaxVelDiff=3.353E-008`,
  `MaxImpulseDiff=7.739E-008`).
- `8/8` інтеграційних тестів passed, `0` `unsafe`, `0` змін `public`/`protected` API у
  `Robust.Shared`.

## Як перевірити конфігурацію фізики

Початкова конфігурація — `broadphase_native = 0`, `solver_native = 0`.
Ізольовані заміри показали виграш для BVH, але комбінацію `2/0` у наведеній серії
не вимірювали. На 30 Гц у режимі `2/2` середній час повного тіку фізики зріс
із 970,2 до 1026,7 мкс. Оновлений `PhysicsQuickBench` окремо перевіряє `2/0`
і `2/2` на 20, 30 і 45 Гц. Перед увімкненням потрібні нові заміри на цільовій мапі
з контролем p99 та кількості переходів на C#.
