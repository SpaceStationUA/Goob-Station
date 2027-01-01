# Production-профіль, аналіз заліза та roadmap оптимізацій

Це історичні знімки сервера та результати окремих стендів до виправлень #1452 і RobustToolbox #6.
Оцінки для 30 і 45 Гц залишаються гіпотезами. Вартість резервного копіювання Power, порційної
обробки Atmos і перевірок перед записом результатів фізики потрібно виміряти повторно.

## 1. Залізо, конфіг і стан сервера (`2026-12-25`)

- **Host CPU**: AMD EPYC 9354P 32-Core Processor, виділено **6 vCPU** (`0–5`, 1 thread/core), Ubuntu Linux x86_64.
- **RAM**: **15 GiB** (working set `8.60 GB`, .NET heap `3377.49 MB -> 3796.00 MB`, `+418.51 MB` за `30.250s` ≈ `13.8 MB/s` або **`692 KB/tick`**).
- **Утилізація CPU**: `process_cpu_seconds_total` зріс на `26.765s` за `30.250s` = **`0.885` ядра (`14.7%` від 6 vCPU)**.
  - Висновок: сервер **строго single-threaded main-loop bound**. Додавання vCPU не прискорить тік; головні важелі — latency головного циклу та зниження алокацій/GC.
- **Поточний `config.toml`**:
  - `[net] tickrate = 20`
  - `[physics] target_minimum_tickrate = 30`
  - `[atmos] space_wind = false`
  - `[npc] max_updates = 64`
  - `[debug] pow3r_disable_parallel = false`
  - `[metrics] enabled = false, runtime = false, host = "172.17.0.1"` (збір вмикався тимчасово лише на час знімків і був одразу вимкнений із перевіркою закриття порту `44880`).
- **Стан вікна збору (раунд 3, ~4 хв після старту)**:
  - `dt_wall = 30.250s`, `dt_sim = 30.250s`, `d_ticks = 605` (`cur_tick: 195006 -> 195611`), `effective_tickrate = 20.00 Hz`.
  - `robust_player_count`: `28 -> 28`.
  - `robust_entities_count`: `127,138 -> 127,163`.
  - `npc_active_count`: `253 -> 254` (`npc_steering_active_count`: `15 -> 12`).
  - `physics_active_mover`: `307 -> 308`.
  - Мережа (out): `18.797 MB` (`621.4 KB/s`, `2053.23 pkt/s`, `2230.98 msg/s`).
  - Мережа (in): `0.994 MB` (`32.9 KB/s`, `1458.68 pkt/s`, `1563.54 msg/s`).
  - БД: `db_read_ops 2.84/s`, `db_write_ops 0.40/s`, `savechanges 2265 -> 2274`.
  - GC-збірок у вікні (`gen0/gen1/gen2`): `0 / 0 / 0` (через великий committed heap `7.89 GB`; реальні паузи виникають періодично після накопичення `+~14 MB/s`).

### Ключова знахідка: 2 substeps фізики при `20 Hz`

У `RobustToolbox/Robust.Shared/Physics/Systems/SharedPhysicsSystem.cs:154`:

```csharp
var targetMinTickrate = (float) _cfg.GetCVar(CVars.TargetMinimumTickrate);
var serverTickrate = (float) _cfg.GetCVar(CVars.NetTickrate);
_substeps = (int)Math.Ceiling(targetMinTickrate / serverTickrate);
```

За `net.tickrate = 20` і `physics.target_minimum_tickrate = 30` сервер виконує **`_substeps = 2` на кожен тік** (`n = 1208` викликів контролерів на `604` тіки = фактичні **40 Hz** фізики).
- Перехід `net.tickrate: 20 -> 30 Hz` зменшує кількість substeps з `2 -> 1`, що **майже вдвічі знижує вартість `PhysicsSystem` на тік** (`4.576 -> ~2.3–2.5 ms/t`) і зменшує сумарні витрати фізики на CPU/с на ~25% (`40 Hz -> 30 Hz`).

---

## 2. Живі таблиці профілю (`2026-12-24` vs `2026-12-25`)

### 2.1. Гістограма кадру (`robust_game_loop_frametime`, 2026-12-25)

| Метрика | Значення |
|---|---:|
| `count` | `605` |
| `sum` | `11963.4 ms` |
| `mean` | `19.774 ms` |
| `p50` | `19.976 ms` |
| `p95` | `32.580 ms` |
| `p99` | поза точною роздільністю попередньої гістограми |
| `> 16.7 ms` (бюджет 60 Hz) | `439.1` тіків (72.6%) |
| `> 20.0 ms` | `301.5` тіків (49.8%) |
| `> 33.3 ms` (бюджет 30 Hz) | `27.3` тіків (4.5%) |
| `> 50.0 ms` (бюджет 20 Hz, реальні лаг-тіки) | **`6.0` тіків (1.0%)** |

### 2.2. Порівняння `robust_server_update_usage` (24.12 ~31p vs 25.12 ~28p)

| Фаза тіку | 24.12 (`~31p`, baseline) | 25.12 (`28p`, `SUM=20.037 ms/t`) | Частка (25.12) | `p95` (25.12) | `p99` (25.12) |
|---|---:|---:|---:|---:|---:|
| `EntitySystems` | `20.679 ms/t` (83.6%) | **`16.703 ms/t`** | 83.4% | `33.508 ms` | `39.470 ms` |
| `GameState` | `3.138 ms/t` (12.7%) | **`2.604 ms/t`** | 13.0% | `4.907 ms` | `9.472 ms` |
| `EntityNet` | — | `0.357 ms/t` | 1.8% | `1.177 ms` | `2.385 ms` |
| `Inputs` | — | `0.304 ms/t` | 1.5% | `0.039 ms` | `0.083 ms` |
| `QueuedDeletion` | — | `0.057 ms/t` | 0.3% | `0.149 ms` | `0.160 ms` |
| `PostEngine` | — | `0.006 ms/t` | 0.0% | `0.010 ms` | `0.030 ms` |
| `Timers` | — | `0.003 ms/t` | 0.0% | `0.010 ms` | `0.010 ms` |
| `ComponentCull` | — | `0.002 ms/t` | 0.0% | `0.010 ms` | `0.019 ms` |
| `PreEngine` + `EntityEventBus` + `NetworkedCVar` + `AsyncTasks` | — | `0.002 ms/t` | 0.0% | `0.010 ms` | `0.010 ms` |

### 2.3. Фази `GameState` (`robust_game_state_update_usage`, `SUM=2.499 ms/t`)

| Фаза | 24.12 (`~31p`) | 25.12 (`28p`) | Частка (25.12) | `p95` | `p99` |
|---|---:|---:|---:|---:|---:|
| `Serialize States` | `1.982 ms/t` | `1.715 ms/t` | 68.6% | `3.147 ms` | `4.854 ms` |
| `Update Chunks & Overrides` | `0.917 ms/t` | `0.694 ms/t` | 27.8% | `1.358 ms` | `1.842 ms` |
| `Get Chunks` | `0.084 ms/t` | `0.082 ms/t` | 3.3% | `0.124 ms` | `0.130 ms` |
| `Clean Dirty` | — | `0.007 ms/t` | 0.3% | `0.033 ms` | `0.048 ms` |
| `Cull History` (`n=40`) | — | `0.001 ms/t` | 0.1% | `0.017 ms` | `0.569 ms` |

### 2.4. Внутрішня розбивка `PhysicsSystem` (`4.576 ms/t`, `n=1208` substeps на `604` тіки)

| Складова | `ms/t` | Частка у `before_solve` / фізиці | `avg` / substep | `p95` / substep | `p99` / substep |
|---|---:|---:|---:|---:|---:|
| `Controllers before_solve` (14 контролерів) | `1.224` | 26.7% фізики | — | — | — |
| — `MoverController` | `0.992` | **81.0% `before_solve`** | `0.497 ms` | `0.903 ms` | `0.980 ms` |
| — `TileFrictionController` | `0.167` | 13.6% `before_solve` | `0.083 ms` | `0.175 ms` | `0.192 ms` |
| — `ClimbSystem` | `0.038` | 3.1% `before_solve` | `0.019 ms` | `0.043 ms` | `0.056 ms` |
| — `ConveyorController` | `0.012` | 1.0% `before_solve` | `0.006 ms` | `0.011 ms` | `0.015 ms` |
| — інші 10 контролерів | `0.015` | 1.3% `before_solve` | `0.001–0.002 ms` | — | — |
| `Controllers after_solve` (14 контролерів) | `0.014` | 0.3% фізики | — | — | — |
| **Залишок (Box2D broadphase / contacts / island / sync)** | **`3.338`** | **73.0% фізики** | — | — | — |
| **Усього `PhysicsSystem`** | **`4.576`** | 100.0% | — | `7.250 ms/t` | `9.966 ms/t` |

> `MoverController` свідомо **не чіпаємо** у server-only PR: `ActiveInputMoverComponent` керує
> клієнтським передбаченням руху, віддачею, гравітацією та tile-movement, тому правки несуть
> ризик mispredict / розсинхрону.

### 2.5. Повний Top-40 `EntitySystems` (`2026-12-25`, 873 активних систем, `16.450 ms/t`, база тіку `20.037 ms/t`)

| # | Система | `ms/t` | `%ES` | `%Tick` | `p95` | `p99` | `>3ms` | `>10ms` | Поточний статус / коментар |
|---:|---|---:|---:|---:|---:|---:|---:|---:|---|
| 1 | `PhysicsSystem` | 4.576 | 27.8% | 22.8% | 7.250 | 9.966 | 560.2 | 5.9 | Етап 3 (2 substeps @ 20 Hz; 1 @ 30 Hz) |
| 2 | `PowerNetSystem` | 2.190 | 13.3% | 10.9% | 3.318 | 4.916 | 82.4 | 0.3 | PR `#1456` (`power-core` / C# SoA+Dirty) |
| 3 | `AtmosphereSystem` | 0.843 | 5.1% | 4.2% | 2.924 | 4.150 | 26.6 | 0.0 | PR `#1458` (`atmos-core` / C# SoA+Fast) |
| 4 | `NPCSystem` | 0.669 | 4.1% | 3.3% | 1.706 | 2.216 | 2.5 | 0.0 | Етап 2b (NPC-тріада) |
| 5 | `TemperatureSystem` | 0.456 | 2.8% | 2.3% | 0.654 | 0.922 | 0.0 | 0.0 | PR `#1458` |
| 6 | `NPCSteeringSystem` | 0.412 | 2.5% | 2.1% | 0.627 | 0.657 | 2.0 | 0.0 | Етап 2b (NPC-тріада) |
| 7 | `PathfindingSystem` | 0.343 | 2.1% | 1.7% | 1.368 | 2.076 | 2.3 | 0.0 | Етап 2b (NPC-тріада) |
| 8 | `UserInterfaceSystem` | 0.340 | 2.1% | 1.7% | 0.583 | 1.222 | 2.3 | 0.0 | `RobustToolbox/Robust.Server` (поза content PR) |
| 9 | `MetabolizerSystem` | 0.313 | 1.9% | 1.6% | 1.429 | **2.767** | 3.9 | 0.0 | Варіант 3 (фази + hot-loop cleanup) |
| 10 | `DecalSystem` | 0.288 | 1.7% | 1.4% | 0.535 | 1.277 | 1.6 | 0.0 | Варіант 3 (skip alloc + pool return) |
| 11 | `BatterySystem` | 0.245 | 1.5% | 1.2% | 0.410 | 0.480 | 0.0 | 0.0 | PR `#1456` |
| 12 | `GunSystem` | 0.244 | 1.5% | 1.2% | 0.412 | 0.437 | 0.0 | 0.0 | Варіант 3 (split `AutoShoot` query) |
| 13 | `DeployableTurretSystem` | 0.184 | 1.1% | 0.9% | 0.278 | 0.291 | 0.0 | 0.0 | Варіант 3 (`HasAmmoFast`) |
| 14 | `SuitSensorSystem` | 0.179 | 1.1% | 0.9% | 0.286 | 0.408 | 0.0 | 0.0 | Варіант 3 (skip unworn + prune reported) |
| 15 | `GasTileOverlaySystem` | 0.160 | 1.0% | 0.8% | 0.799 | 0.964 | 1.0 | 0.3 | Варіант 3 (fix empty packet bug + pool return) |
| 16 | `StomachSystem` | 0.155 | 0.9% | 0.8% | 0.409 | 0.903 | 0.0 | 0.0 | `Content.Shared/` (поза server-only PR) |
| 17 | `TriggerSystem` | 0.148 | 0.9% | 0.7% | 0.781 | 0.950 | 0.0 | 0.0 | `Content.Shared/` (поза server-only PR) |
| 18 | `DrainSystem` | 0.145 | 0.9% | 0.7% | 0.261 | 0.288 | 1.0 | 0.0 | `Content.Shared/` (поза server-only PR) |
| 19 | `WoundSystem` | 0.129 | 0.8% | 0.6% | 0.192 | 0.381 | 0.0 | 0.0 | `Content.Shared/` (поза server-only PR) |
| 20 | `RespiratorSystem` | 0.121 | 0.7% | 0.6% | 0.238 | **2.394** | 2.8 | 0.0 | Варіант 3 (фази + cached queries) |
| 21 | `ShadowkinLightSystem` | 0.120 | 0.7% | 0.6% | **1.220** | **1.449** | 0.0 | 0.0 | Варіант 3 (potential sort + early exit) |
| 22 | `ApcSystem` | 0.113 | 0.7% | 0.6% | 0.186 | 0.195 | 0.0 | 0.0 | Варіант 3 (`IsAnyUiOpen` fast-path) |
| 23 | `ESScreenshakeSystem` | 0.105 | 0.6% | 0.5% | 0.186 | 0.222 | 0.0 | 0.0 | — |
| 24 | `ToolSystem` | 0.095 | 0.6% | 0.5% | 0.169 | 0.191 | 0.0 | 0.0 | — |
| 25 | `IgnitionSourceSystem` | 0.094 | 0.6% | 0.5% | 0.172 | 0.191 | 0.0 | 0.0 | — |
| 26 | `SpreaderSystem` | 0.092 | 0.6% | 0.5% | 0.281 | 0.397 | 0.0 | 0.0 | — |
| 27 | `BloodstreamSystem` | 0.092 | 0.6% | 0.5% | 0.176 | **1.328** | 0.0 | 0.0 | Варіант 3 (server-only stagger + `DirtyField`) |
| 28 | `PainSystem` | 0.087 | 0.5% | 0.4% | 0.191 | 0.266 | 0.0 | 0.0 | — |
| 29 | `SiliconChargeSystem` | 0.072 | 0.4% | 0.4% | 0.107 | 0.126 | 0.0 | 0.0 | — |
| 30 | `EmitSoundSystem` | 0.069 | 0.4% | 0.3% | 0.176 | 0.257 | 0.0 | 0.0 | — |
| 31 | `BatteryInterfaceSystem` | 0.069 | 0.4% | 0.3% | 0.122 | 0.130 | 0.0 | 0.0 | — |
| 32 | `OreSiloSystem` | 0.068 | 0.4% | 0.3% | 0.120 | 0.151 | 0.0 | 0.0 | — |
| 33 | `EmergencyLightSystem` | 0.066 | 0.4% | 0.3% | 0.096 | 0.127 | 0.0 | 0.0 | — |
| 34 | `SolutionInjectWhileEmbeddedSystem` | 0.065 | 0.4% | 0.3% | 0.116 | 0.130 | 0.0 | 0.0 | — |
| 35 | `XATMagnetSystem` | 0.063 | 0.4% | 0.3% | 0.098 | 0.126 | 0.0 | 0.0 | — |
| 36 | `BleedingSplatterSystem` | 0.062 | 0.4% | 0.3% | 0.124 | 0.186 | 0.0 | 0.0 | — |
| 37 | `StepTriggerSystem` | 0.062 | 0.4% | 0.3% | 0.086 | 0.121 | 0.0 | 0.0 | — |
| 38 | `AtmosDeviceSystem` | 0.058 | 0.4% | 0.3% | 0.111 | 0.128 | 0.0 | 0.0 | — |
| 39 | `VocalizationSystem` | 0.056 | 0.3% | 0.3% | 0.085 | 0.339 | 0.0 | 0.0 | — |
| 40 | `RadiationSystem` | 0.055 | 0.3% | 0.3% | 0.003 | **1.332** | 0.0 | 0.0 | Варіант 3 (zero-source fast-path + zero-alloc DDA) |

**Rollup**:
- Top 5: **`8.733 ms/t`** (53.1% `EntitySystems`)
- Top 10: **`10.429 ms/t`** (63.4% `EntitySystems`)
- Top 20: **`12.140 ms/t`** (73.8% `EntitySystems`)
- Top 40: **`13.703 ms/t`** (83.3% `EntitySystems`)
- Решта `833` систем: **`2.747 ms/t`** (16.7% `EntitySystems`)

### 2.6. Чому `EntitySystems p95=33.51ms / p99=39.47ms` (ефект 1 Гц "thundering herd")

Усі сутності, ініціалізовані разом під час `MapInit`, отримують однакове `NextUpdate = CurTime + Interval`:
- `MetabolizerSystem` (1s): `mean=0.313ms`, але **`p99=2.767ms`** (`>3ms: 3.9` тіків).
- `RespiratorSystem` (2s): `mean=0.121ms`, але **`p99=2.394ms`** (`>3ms: 2.8` тіків).
- `BloodstreamSystem` (3s): `mean=0.092ms`, але **`p99=1.328ms`**.
- `RadiationSystem` (1s/gridcast): `mean=0.055ms`, **`p95=0.003ms`**, але **`p99=1.332ms`**.
- `ShadowkinLightSystem` (вже рознесений по фазах, але без сортування): `mean=0.120ms`, але **`p95=1.220ms / p99=1.449ms`**.

Коли ці системи збігаються на одному й тому самому тіку (разом із `AtmosphereSystem p99=4.150ms` і `PowerNetSystem p99=4.916ms`), тік підскакує на **`+16–22 ms` над середнім**. Детермінований зсув фази на один body-slot (із збереженням інваріанту `Metabolizer` перед `Respirator` для кожного тіла) зрізає пік на `1/N` кількості тіків у вікні (`20` тіків на `20 Hz`).

---

## 3. Оновлений бюджет тіку: виміряні локальні результати vs екстраполяція на prod

### 3.1. Підтверджені локальні виміри попередніх PR (macOS M1 Pro, Release)

| PR | Область | Виміряний локальний ефект |
|---|---|---|
| [`#1452`](https://github.com/SpaceStationUA/Goob-Station/pull/1452) + `RobustToolbox#3` | PVS Blood ABI 3 (`wire=1`) | `40p Static`: `-17…-27%`; `40p Dirty + serialize=1`: **`111.8 -> 104.4 ms (−6.6%)`, alloc `−23.4%`**; `3p Dirty + serialize=1`: **`21.6 -> 16.4 ms (−23.9%)`, alloc `−12.1%`** |
| [`#1456`](https://github.com/SpaceStationUA/Goob-Station/pull/1456) | PowerNet + Battery (`power-core` ABI 1 / C# SoA+Dirty) | `delta`: **`903.5 -> 36.3–37.9 us (23.9–24.9x)`** steady, **`9.6–9.9x`** churn; `box`: `20.5x`; `saltern`: `17.1x`; `0` shadow mismatches (`maxDiff=0`) |
| [`#1458`](https://github.com/SpaceStationUA/Goob-Station/pull/1458) | Atmosphere + Temperature (`atmos-core` ABI 1 / C# SoA+Fast) | `delta`: **`974.1 -> 377.7 us (2.58x)`**, `p99 13.2 -> 3.0 ms`, `88.4 -> 4.4 KB/t`; `saltern`: `2.83x`; `box`: `2.89x` (чистий прогін); `0` shadow mismatches |

> Примітка для Linux production: `.so` файли для `pvs-core` (ABI 3), `power-core` (ABI 1) та
> `atmos-core` (ABI 1) потребують перезбірки з Ubuntu 22.04 sysroot (на macOS-хості його немає).
> Поки `.so` не зібрані, C# SoA-режими (`power.native = 3`, `atmos.native = 3`) уже дають майже
> весь виграш PowerNet і більшу частину виграшу Atmosphere без залежності від нативного `.so`.

### 3.2. Прогноз бюджету тіку (на базі prod-знімка 2026-12-25: `28p`, `20.04 ms/t` @ `20 Hz`)

| Компонент тіку | 25.12 prod baseline | Після `#1452+#1456+#1458` (прогноз) | Після + Варіант 3 (прогноз) | Коментар |
|---|---:|---:|---:|---|
| `PowerNetSystem` + `BatterySystem` | `2.435 ms` | `~0.15–0.45 ms` | `~0.15–0.45 ms` | Екстраполяція `power.native = 2/3` |
| `AtmosphereSystem` + `TemperatureSystem` | `1.299 ms` | `~0.45–0.65 ms` | `~0.45–0.65 ms` | Екстраполяція `atmos.native = 2/3` + значно нижчий p99 |
| `GameState` (PVS) | `2.604 ms` | `~2.10–2.35 ms` | `~2.10–2.35 ms` | Найбільший ефект на GC і 50–80 гравцях |
| `PhysicsSystem` (2 substeps @ 20 Hz) | `4.576 ms` | `4.576 ms` | `4.576 ms` (`~2.3–2.5` @ `30 Hz`) | Скидається вдвічі при `net.tickrate = 30` |
| NPC-тріада (`NPC` + `Steering` + `Pathfinding`) | `1.424 ms` | `1.424 ms` | `1.424 ms` | Наступний етап (Етап 2b) |
| Варіант 3 цільові системи (`Metab`, `Decal`, `Gun`, `Turret`, `Suit`, `GasOverlay`, `Resp`, `Shadow`, `Apc`, `Blood`, `Rad`) | `1.869 ms` (`p99` накладення `+10–15 ms`) | `1.869 ms` | `~0.9–1.3 ms` + зняття 1 Гц піків | 100% server-only, точна екстраполяція після живого заміру |
| Решта ~855 систем + `EntityNet`/`Inputs`/I/O | `5.830 ms` | `~5.7 ms` | `~5.6 ms` | `UserInterfaceSystem` та `Shared/` поки не чіпаємо |
| **Усього `mean` за тік (@ 20 Hz)** | **`~20.04 ms`** | **`~16.3–17.0 ms`** | **`~15.2–16.0 ms`** | Економія **~4.0–4.8 ms (~20–24%)** @ 20 Hz |
| **Усього `mean` за тік (@ 30 Hz, 1 substep)** | — | `~14.0–14.8 ms` | **`~12.9–13.8 ms`** | За рахунок Physics `2 -> 1` substep (бюджет `33.3 ms`) |

*Чесне уточнення:* колонки прогнозу — екстраполяція локальних бенчмарків на один prod-знімок
спокійного початку раунду (4 хв). Остаточні цифри мають підтверджуватись живим A/B-заміром на сервері.

### 3.3. Локальні результати Варіанта 3 (`ServerTickQuickBench --quick-stagger delta`)

Виміри на `Maps/_Goobstation/delta.yml`, Release, macOS M1 Pro, `players=24`, `warmup=40`,
`iters=120` (`6.0s` @ `20 Hz`, `dt=0.05s`). Кількість сутностей: `respirators=198`,
`metabolizers=960`, `bloodstreams=204`, `guns=276`, `turrets=39`, `suits=360`, `apcs=187`,
`radReceivers=211`.

| Система | ДО (`mean / p95 / p99 / max us`, `alloc B/t`) | ПІСЛЯ Run 1 (`mean / p95 / p99 / max us`, `alloc B/t`) | ПІСЛЯ Run 2 (`mean / p95 / p99 / max us`, `alloc B/t`) | Ключовий ефект |
|---|---:|---:|---:|---|
| `MetabolizerSystem` | `653.2 / 2696.5 / 8597.2 / 11814.8`, `39421` | `363.7 / 502.2 / 606.7 / 1523.2`, `37044` | `595.3 / 798.2 / 882.9 / 910.5`, `37044` | **`p99: 9.7–14.2×`**, `−2.4 KB/t` |
| `RespiratorSystem` | `426.5 / 107.4 / 13654.9 / 17553.5`, `90751` | `348.3 / 647.4 / 1394.5 / 4411.9`, `90753` | `485.7 / 958.2 / 5431.8 / 5857.0`, `90755` | **`p99: 2.5–9.8×`**, `max: 3.0–4.0×` |
| `BloodstreamSystem` | `155.8 / 45.2 / 5649.5 / 6552.5`, `22419` | `90.0 / 132.2 / 196.0 / 229.1`, `22266` | `146.2 / 205.6 / 293.5 / 306.2`, `22266` | **`p99: 19.2–28.8×`**, `max: 21.4–28.6×` |
| `ThermalRegulatorSystem` | `75.7 / 299.3 / 727.0 / 776.0`, `1392` | `45.0 / 58.0 / 67.5 / 68.6`, `1399` | `73.5 / 92.2 / 96.9 / 100.3`, `1399` | **`p99: 7.5–10.8×`**, `max: 7.7–11.3×` |
| `ShadowkinLightSystem` | `444.1 / 11.2 / 9259.8 / 9341.2`, `3291` | `297.6 / 6.4 / 5075.2 / 11074.3`, `2286` | `342.5 / 15.7 / 7033.0 / 7437.0`, `2286` | `mean: −23…−33%`, `p99: −24…−45%`, **`alloc: −30.5%`** |
| `RadiationSystem` (active) | `696.8 / 3.3 / 7655.8 / 46996.4`, `75628` | `523.8 / 4.3 / 6762.6 / 36131.8`, `74619` | `703.9 / 0.7 / 8015.1 / 50004.1`, `74663` | `−1.0 KB/t`; Run 1 `mean −25%` (Run 2 OS-шум) |
| **`RadiationSystem (0-src gc)`** | `141.4 / 165.2 / 166.1 / 166.1`, **`12424`** | **`13.2 / 13.3 / 13.3 / 13.3`, `0`** | **`29.7 / 30.1 / 30.1 / 30.1`, `0`** | **`4.8–10.7×` швидше, `0 B/t`** |
| `GunSystem` | `149.7 / 260.6 / 325.4 / 366.5`, `0` | `43.4 / 79.5 / 110.4 / 139.1`, `0` | `140.7 / 192.6 / 243.8 / 269.4`, `0` | `Run 1: 3.45×`; `Run 2: p99 −25%` |
| `DeployableTurretSystem` | `27.9 / 57.7 / 66.2 / 84.0`, `0` | `11.6 / 18.5 / 21.7 / 23.8`, `0` | `20.7 / 27.2 / 30.3 / 31.8`, `0` | **`p99: 2.2–3.1×`** |
| `SuitSensorSystem` | `57.9 / 146.9 / 179.8 / 184.2`, `120` | `22.7 / 56.1 / 62.8 / 81.0`, `120` | `67.6 / 119.5 / 137.9 / 157.6`, `120` | `Run 1: 2.55×`; `Run 2: p99 −23%` |
| `DecalSystem` | `154.7 / 182.4 / 1383.7 / 1537.9`, `248` | `100.7 / 126.6 / 146.3 / 161.0`, `248` | `114.4 / 146.6 / 164.5 / 165.7`, `248` | **`p99: 8.4–9.5×`**, `mean: −26…−35%` |
| `GasTileOverlaySystem` | `39.5 / 245.4 / 288.5 / 299.8`, `48` | `24.3 / 137.3 / 198.5 / 199.5`, `50` | `37.1 / 230.4 / 277.7 / 286.0`, `50` | `Run 1: mean −38%`; **0 порожніх пакетів** |
| **`ApcSystem`** | `89.0 / 145.2 / 198.3 / 203.4`, **`4488`** | **`46.6 / 81.6 / 152.8 / 164.9`, `0`** | **`80.9 / 122.0 / 144.4 / 185.6`, `0`** | **`4488 -> 0 B/t` (знято boxing)** |
| **`1Hz-HERD (6 systems)`** | `2452.1 / 17293.7 / 35208.7 / 47448.9` | **`1668.3 / 5850.2 / 11793.4 / 36880.1`** | **`2347.0 / 8021.2 / 10077.1 / 51015.6`** | **`p95: 2.2–3.0×`, `p99: 3.0–3.5×`** |
| **`COMBINED (all 12)`** | `2970.7 / 18020.1 / 36123.9 / 48522.7`, `237807` | **`1917.7 / 6193.4 / 12143.5 / 37501.3`**, `228785` | **`2808.3 / 8546.8 / 10727.5 / 51833.0`**, `228831` | **`p95: 2.1–2.9×`, `p99: 3.0–3.4×`, `−9.0 KB/t`** |

*Чесна інтерпретація:*
- Run 2 мав помітно нижчу частоту/більше фонового навантаження ОС (це видно по синхронному
  зростанню `mean` на всіх системах відносно Run 1), проте **структурні виграші від фазового
  рознесення та прибирання алокацій відтворилися на 100% в обох прогонах**: `p99` для 4
  синхронізованих систем тіла впав у **2.5–28.8×**, `RadiationSystem (0-src)` — у **4.8–10.7×**
  з `0 B/t`, `ApcSystem` — `4488 -> 0 B/t`, `COMBINED p95/p99` — у **~2.1–3.4×** (`−9.0 KB/t`).
- Майже весь залишковий `10–12 ms` пік у `COMBINED` створюють дві burst-системи
  (`RadiationSystem` з активними джерелами та `ShadowkinLightSystem` raycast-и), які є
  природними кандидатами для окремого дроблення по тіках, якщо `p99` буде заважати на проді.

---

## 4. Матриця тікрейту та стелі онлайну (`EPYC 9354P 6 vCPU`, одиночний головний потік)

Оцінка враховує запас під бойові сплески / пожежі / розгерметизацію (безпечний `mean` ≈ 45–55% бюджету тіку, щоб `p99 < бюджету`):

| Етап | `20 Hz` (бюджет `50 ms`) | `30 Hz` (бюджет `33.3 ms`, **1 substep!**) | `45 Hz` (бюджет `22.2 ms`) | `60 Hz` (бюджет `16.7 ms`) |
|---|---|---|---|---|
| **0. Prod Baseline (як є)** | ~28–45p (вже є 1% `>50ms` на 28p) | ~20–28p (потрібен новий замір p99) | Ні | Ні |
| **1. `#1452 + #1456 + #1458`** | ~50–65p комфортно | ~35–45p (комфортний `mean ~14.5ms`) | Лише малий онлайн (~15–20p) | Ні |
| **2. + Варіант 3 + NPC-тріада** | ~65–85p | **~45–60p** (стабільний `p99`, низькі фрізи) | ~25–35p | Лише порожній / ~10–15p |
| **3. + Physics/Serialize оптимізація** | ~80–110p+ | ~65–85p+ | ~40–55p | **~25–35p** (ціль потребує зниження `PhysicsSystem` + `Serialize States`) |

---

## 5. Пріоритезований roadmap

1. **Варіант 3 (поточний PR, 100% server-only, низький ризик)**:
   - Фазове рознесення 1 Гц систем (`MetabolizerSystem`, `RespiratorSystem` у тій же фазі тіла, `BloodstreamSystem`, `ThermalRegulatorSystem`).
   - Точкові фікси Top-20 (`MetabolizerSystem`, `RespiratorSystem`, `ShadowkinLightSystem`, `RadiationSystem`, `GunSystem.AutoFire`, `DeployableTurretSystem`, `SuitSensorSystem`, `GasTileOverlaySystem`, `DecalSystem`, `ApcSystem`).
2. **Етап 2b — NPC-тріада (`1.424 ms/t`, 100% server-only)**:
   - `NPCSystem` (`0.669 ms`), `NPCSteeringSystem` (`0.412 ms`), `PathfindingSystem` (`0.343 ms`, `p99=2.076 ms`).
   - Спершу локальний фазовий профіль (скільки йде в `EntityLookup` / utility queries / `A*`), потім кешування й можливо Blood-ядро для pathfinding/steering.
3. **Етап 3 — Збірка Linux `.so` і живий canary на сервері**:
   - Перезбірка `libpvs_core.so` (ABI 3), `libpower_core.so` (ABI 1), `libatmos_core.so` (ABI 1) на Ubuntu 22.04.
   - Поетапне вмикання режимів на проді + збір свіжого 20 Hz vs 30 Hz профілю (перевірити реальну економію від `2 -> 1` substep фізики!).
4. **Етап 4 — `PhysicsSystem` (`4.58 ms/t` @ 20 Hz) та `Serialize States` (`1.72 ms/t`)**:
   - Фазовий профіль Box2D core (`3.338 ms/t` broadphase/contacts/island/sync) та серіалізації GameState.
   - Окремі дизайн-рішення для `RobustToolbox` без порушення клієнтського передбачення.

---

## Результати оптимізації NPC-тріади (`feat/npc-triad-optim`, Blood `path-core` ABI 1)

Нижче наведено перевірені результати Phase 0 → Phase 1A → Phase 1B → Phase 2A → Phase 2B для NPC-тріади
(`NPCSystem`, `NPCSteeringSystem`, `PathfindingSystem`) на `--quick-npc delta`
(`warmup=40, iters=120, dt=0.05s`, Release, macOS M1 Pro), а також same-process порівняння
`PATH_COMPARE=1` і прогноз оновленого рядка бюджету тіку.

### Phase 0 → Phase 1A → Phase 1B (`--quick-npc delta`)

**Scenario A** (~250 активних HTN NPC, 15 steering):

| Система | Phase 0 | Phase 1A | Phase 1B (`final2`) |
|---|---:|---:|---:|
| `NPCSystem.Update` | `87.6 us / 13 716 B/t` | `166.2 us / 13 549 B/t` | **`46.5 us (p50 39.1) / 8 927 B/t`** (`final3`: `8 732 B/t`) |
| `NPCSteeringSystem.Update` | `188.5 us / 13 983 B/t` | `246.4 us / 12 361 B/t` | **`151.5 us / 8 107 B/t`** (`final3`: `8 072 B/t`) |
| `PathfindingSystem.Update` | `663.3 us (p99 5605.3) / 28 090 B/t` | `291.5 us (p99 489.8) / 11 541 B/t` | `305.3 us / 7 929 B/t` |
| **`COMBINED (NPC triad)`** | **`939.4 us / 55 788 B/t`** | **`704.1 us / 37 451 B/t`** | **`503.3 us / 24 962 B/t`** |

**Scenario B** (80 активних steerer-ів):

| Система | Phase 0 | Phase 1A | Phase 1B (`final2`) |
|---|---:|---:|---:|
| `NPCSteeringSystem.Update` | `907.6 us (11.3 us/mob) / 72 830 B/t` | `1 214.8 us (15.2 us/mob) / 64 548 B/t` | **`737.7 us (9.2 us/mob) / 42 409 B/t`** (`final3`: `42 401 B/t`) |

Розбивка алокацій steering: `~20 KB/t` (`250 B/steerer/t`) знято guard-ом на `Log.Debug`
форматування stuck-стану; решта `~39 KB/t` — ланцюжок `RequestPath`/`GetPathSafe`
async/`Task`/`CTS` + `~2.6 KB/t` broadphase lookup.

**Scenario C1** (A*/BFS burst, 20 req/t):

| Система | Phase 0 | Phase 1A | Phase 1B (`final2`) |
|---|---:|---:|---:|
| `PathfindingSystem.Update` | `3 310.8 us (p99 4761.8) / 165.5 us/path / 238 214 B/t` | `1 356.6 us (p99 3792.2) / 67.8 us/path / 35 223 B/t` | **`1 245.6 us (p99 2121.7) / 62.3 us/path / 31 933 B/t`** |

**Scenario C2** (A*/BFS burst + 13 dirty chunks / 0.5s):

| Система | Phase 0 | Phase 1A | Phase 1B (`final2`) |
|---|---:|---:|---:|
| `PathfindingSystem.Update` | `3 139.9 us (p99 5365.1 / max 5819.1) / 237 192 B/t` | `1 386.9 us (p99 2704.9 / max 2784.4) / 33 374 B/t` | **`1 318.9 us (p99 2438.4 / max 2508.3) / 33 737 B/t`** |
| `UpdateGrid isolated` | `1 720.0 us avg / 2 719.8 us max / 63 983 B/grid-tick` | `1 337.6 us avg / 1 428.5 us max / 22 789 B/grid-tick` | **`726.4 us avg / 793.1 us max / 22 751 B/grid-tick`** |

### Phase 2A — standalone Blood `Tools/native/path-core` (ABI 1, Blood 0.0.23, `--release --opt 3`)

- `blood check`: `ok`; `blood test --release`: `4/4 passed`.
- `python3 tests/path_stress.py libpath_core.dylib`: `ALL OK` (ABI 1, `sizeof(RawPathArgs) == 200`,
  align `8`, invalid args zero mutations, flags/costs/sentinels/distance/NodeLimit/stamp reuse,
  `8×200×4` concurrency `validate=0/1`).
- Синтетична сітка 20,000 вузлів (`142×142` cropped, 400 запитів, `req_flags=18`):

| Solver | mean | p50 | p95 | p99 |
|---|---:|---:|---:|---:|
| A* | `18.52 us/path` | `13.58 us` | `48.54 us` | `58.46 us` |
| BFS | `52.05 us/path` | `51.79 us` | `54.92 us` | `60.04 us` |

### Phase 2B — same-process `PATH_COMPARE=1` (`delta`, `warmup=40, iters=120, dt=0.05s, seed=42`)

**Scenario A:**

| Режим | mean us | p50 us | p95 us | p99 us | max us | us/path | alloc B/t | path/noPath |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| `0` C# opt baseline | 317.1 | 330.1 | 501.5 | 575.7 | 640.1 | 43.2 | 8242 | 880/0 |
| `3` C# SoA control | 125.1 | 124.6 | 208.2 | 307.2 | 320.7 | 17.1 | 3271 | 880/0 |
| `2` Blood native cutover | **58.1** | **56.2** | **85.9** | **123.9** | **172.0** | **7.9** | 3556 | 880/0 |
| `1` Blood shadow | 202.8 | 218.0 | 300.4 | 349.8 | 363.9 | 27.7 | 7580 | 880/0 |

**Scenario C1:**

| Режим | mean us | p50 us | p95 us | p99 us | max us | us/path | alloc B/t | path/noPath |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| `0` C# opt baseline | 1877.3 | 1457.8 | 3686.3 | 5547.8 | 5688.4 | 75.1 | 51592 | 1200/1798* |
| `3` C# SoA control | 538.5 | 490.5 | 860.3 | 1058.4 | 2098.5 | 26.9 | 3774 | 960/1440 |
| `2` Blood native cutover | **292.7** | **276.8** | **421.6** | **498.6** | **723.1** | **14.6** | 3714 | 960/1440 |
| `1` Blood shadow | 1668.4 | 1580.1 | 2371.4 | 2962.6 | 2985.7 | 83.4 | 35425 | 960/1440 |

**Scenario C2:**

| Режим | mean us | p50 us | p95 us | p99 us | max us | us/path | alloc B/t | path/noPath | grid avg/max/alloc |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| `0` C# opt baseline | 1502.3 | 1304.1 | 2919.0 | 3244.8 | 4091.5 | 75.1 | 34305 | 960/1440 | 1628.3/1823.7/22913 |
| `3` C# SoA control | 833.8 | 523.4 | 2360.5 | 3641.7 | 5775.9 | 41.7 | 6154 | 960/1440 | 2077.7/3843.1/23027 |
| `2` Blood native cutover | **541.4** | **335.7** | **1966.7** | **2726.9** | **4182.5** | **27.1** | 6172 | 960/1440 | 1876.3/3364.3/23081 |
| `1` Blood shadow | 1965.6 | 1643.2 | 3409.0 | 4443.4 | 4718.6 | 98.3 | 37542 | 960/1440 | 1603.4/1915.5/22745 |

\* У C1 для режиму `0` завершилося `2998` запитів, включно із залишком прогріву.
Інші режими обробили `2400`. Для прямого порівняння потрібно повторити замір із
порожньою чергою після прогріву та звірити кількість запитів наприкінці.

Shadow parity proof: `checks=5680 mismatches=0 maxCostDiff=0 fallbacks=0`.
Backend counters: mode `3` — `A*=3760 BFS=1920 fallbacks=0`; mode `2` — `A*=3760 BFS=1920 fallbacks=0`.

Ключові прискорення:
- Blood (`mode 2`) проти Fair C# SoA (`mode 3`): **`2.15x`** на A (`125.1 → 58.1 us`),
  **`1.84x`** на C1 (`538.5 → 292.7 us`), **`1.54x`** на C2 (`833.8 → 541.4 us`).
- Blood (`mode 2`) проти Phase 0: **`11.4x`** mean / **`45.2x`** p99 на A
  (`663.3 → 58.1 us`, p99 `5605.3 → 123.9 us`). **`5.8x`** mean / **`-97.4%`** алокацій
  на C2 (`3139.9 → 541.4 us`, `237 192 → 6 172 B/t`).
- Інтеграційні тести: `12/12 passed` (`NPCTest`, `MomentumSteeringTest`,
  `PathfindingNativeParityTest`), `0` errors, `0` нових warnings, `0` `unsafe`-блоків.

### Оновлений NPC-рядок бюджету тіку та кумулятивна проєкція

| Компонент тіку | 25.12 prod baseline (calm) | Оновлений прогноз | Економія / коментар |
|---|---:|---:|---|
| NPC-тріада (`NPC` + `Steering` + `Pathfinding`) | `1.424 ms/t` | **`~0.45–0.65 ms/t`** | **`~0.8–1.0 ms/t` calm / `~1.5–2.5+ ms/t` combat + slashing p99 spikes**; C# HTN/Steering + Blood `path-core` (`path.native = 2`, fallback на `3`/`0`) |

Кумулятивна проєкція: NPC-тріада додає до економії §3.2 ще `~0.8–1.0 ms/t` у спокійному
режимі та `~1.5–2.5+ ms/t` у бою разом зі зрізанням p99-сплесків; для deployment на Linux
потрібна крос-компіляція `libpath_core.so` (Ubuntu 22.04 sysroot) або безпечний C# SoA-режим
`path.native = 3`.

**Статус roadmap:** Етап 2b (NPC-тріада) **виконано й перевірено** (Phase 0 → 1A → 1B C#-оптимізації
+ Phase 2A standalone Blood `path-core` ABI 1 + Phase 2B інтеграція `path.native` і `PATH_COMPARE=1`,
`0` shadow mismatches). Далі: задеплоїти/профілювати stacked стек на проді (живий A/B-замір
`20 Hz` vs `30 Hz`) або профілювати `PhysicsSystem` internals (Етап 4).

---

## Живий production-знімок 38.5-ї хвилини раунду (`2026-12-25`, `32p`)

### Знімок прода на 38.5-й хвилині раунду (`2026-12-25`, `33→32p`, `170k` сутностей, `20 Hz`)

- **Вікно:** `dt_wall=30.230s`, `dt_sim=29.750s`, `d_ticks=595`, `effective_tickrate=19.68 Hz` (втрата `0.48s` за `30s` — сервер уже лагає на `20 Hz`).
- **Гістограма `robust_game_loop_frametime`:** `mean=27.045 ms`, `p50=23.829 ms`, `>33.3 ms: 109.7` (`18.4%`), **`>50.0 ms: 35.0` (`5.9%`)**.
  Попередня гістограма мала останню скінченну межу близько 38,44 мс. З неї неможливо
  відновити p95, p99 чи точну кількість тіків понад 50 мс. Наведені 35 тіків потребують
  окремої перевірки. Якщо цей лічильник точний, обидва перцентилі перевищують 50 мс.
- **Сумарний update:** `SUM=27.340 ms/t`: `EntitySystems 22.439 ms/t (82.1%, p95=39.756, p99=40.960)`, `GameState 3.830 ms/t (14.0%, p95=8.453, p99=17.459)`, `EntityNet 0.602 ms/t`, `Inputs 0.310 ms/t`.
- **`GameState` (`SUM=3.662 ms/t`):** `Serialize States 2.541 ms/t (p99=10.512)`, `Update Chunks & Overrides 0.980 ms/t (p99=4.177)`, `Get Chunks 0.118 ms/t`.
- **CPU/RAM/GC:** `1.218` ядра (`20.3%` від 6 vCPU), `169 987 -> 169 997` сутностей, `dotnet_total_memory_bytes: 4687.25 -> 4170.83 MB`, `gen0=1, gen1=0, gen2=1`. Мережа out: `774.4 KB/s` (`2456.00 pkt/s`).
- **Ключові базові системи на 38.5-й хв:**
  - `PhysicsSystem 6.507 ms/t` (`p95=10.568, p99=16.834, >10ms: 37.3`, 2 substeps `n=1190`: `MoverController 1.515 ms`, інші контролери `0.313 ms`, Box2D core `4.679 ms`);
  - `PowerNetSystem 2.309 ms` + `BatterySystem 0.317 ms` = `2.626 ms/t` (`PowerNet p99=10.334`);
  - NPC-тріада `2.209 ms/t` (`NPCSystem 1.300 ms / p99=4.898`, `NPCSteeringSystem 0.456 ms`, `PathfindingSystem 0.453 ms / p99=3.907`);
  - `AtmosphereSystem 1.107 ms` + `TemperatureSystem 0.124 ms` = `1.231 ms/t` (`Atmos p99=5.019`);
  - Цільові системи хвоста 38.5-ї хв: `SpreaderSystem 0.178 ms (p99=1.422)`, `PollenEmitterSystem 0.154 ms`, `OreSiloSystem 0.144 ms`, `IgnitionSourceSystem 0.120 ms`, `BiomeSystem 0.117 ms`, `SolutionInjectWhileEmbeddedSystem 0.083 ms`.

---

## Результати Пункту 1 (`feat/server-midround-tail-optim`)

100% server-only, `--quick-tail delta`, `warmup=40, iters=120, dt=0.05s, seed=42`:

| Система | Phase 0 (`mean us / B/t`) | Phase 1A (`mean us / B/t`) | Phase 1B (`mean us / p99 / B/t`) | Ефект |
|---|---:|---:|---:|---|
| `NPCUtilitySystem` (60 q/t) | `13 729.5 / 625 176` | `8 626.2 / 387 816` *(run5: `7 650.3`)* | `8 635.3 / 11 323.6 / 387 816` | **−37…−44% mean, −38.0% alloc** |
| `SpreaderSystem` (Idle 0) | `0.1 / 54` | `0.1 / 54` | `0.1 / 0.1 / 0` | **`0 B/t` на простої** |
| `SpreaderSystem` (Active 50) | `26.9 / 2 458` | `38.1 / 2 458` | `11.2 / 75.0 / 2 280` | **2.4× mean, p99 `183 → 75 us`** |
| `PollenEmitterSystem` (250+150) | `51.3 / 6 039` | `28.3 / 6 033` | `8.8 / 49.8 / 6 033` *(max `2177.5 → 146.5`)* | **5.8× mean, 14.9× max** |
| `IgnitionSourceSystem` (715/6) | `30.5 / 0` | `16.7 / 0` | `11.4 / 13.1 / 0` | **2.7× mean, `0 B/t`** |
| `SolutionInjectWhileEmbedded` (300/4) | `40.9 / 1 555` | `31.5 / 1 555` | `27.6 / 54.5 / 1 555` | **−32.5% mean** |
| `OreSiloSystem` (`32p × 30`) | `75.4 / 4 704` | `62.4 / 4 704` | `20.1 / 23.2 / 0` | **3.8× mean, `4 704 → 0 B/t`** |
| `OreSiloSystem` (`64p × 30`) | `92.9 / 9 408` | `79.8 / 9 408` | `25.6 / 26.6 / 0` | **3.6× mean, `9 408 → 0 B/t`** |
| `BiomeSystem.Update` | — (`biomeComponents=0` на `delta`) | — | early-out + reuse `_unloadTiles` + skip `LoadChunkMarkers` без pending | Безпечний server-only фікс для біом-мап |

- **Паритет:** `nonEmpty=4800`, `entityHits=37800`, `winnerSum(all)=324626760`, `winnerXor(tick0)=4245`, `emitted=90, expired=56`, **21/21** тестів passed (`MidRoundTailOptimizationsTest` + `NPCTest` + `MomentumSteeringTest` + `PathfindingNativeParityTest` + `OreSilo|Biome|Spreader|Pollen|Ignition`), `0 Error(s)`, `0` нових warnings, `0` `unsafe`.
- **Ключовий інсайт з профілю Фази 1A:** приблизно `~5.2 ms/t` (~60% решти часу `NPCUtilitySystem`) сидить у **`EntityLookupSystem.GetEntitiesInRange<T>`** — це прямо підсилює пріоритет **Пункту 2 (`PhysicsQuickBench` → Blood `broadphase-core`)**, який одночасно прискорить і `PhysicsSystem`, і всі NPC-сенсори.

### Оновлений прогноз бюджету тіку на `32p / 38.5 хв` (`27.34 ms/t` baseline)

Додаючи до стеку `#1452+#1456+#1458+#1460+#1463` (`~20.9–22.6 ms/t` @ `20 Hz`, `~16.9–18.8 ms/t` @ `30 Hz`) ще `~0.7–1.1 ms/t` економії від `NPCUtilitySystem` + 5 систем хвоста:

- **`20 Hz` (бюджет `50.0 ms`):** **`~19.9–21.8 ms/t`** (проти `27.34 ms/t` з лагом `19.68 Hz` зараз).
- **`30 Hz` (бюджет `33.3 ms`, 1 substep фізики):** **`~16.0–18.0 ms/t`** (~50–54% бюджету на 32 гравцях посеред раунду).
- **Статус roadmap:** Пункт 1 **виконано й перевірено**; далі — **Пункт 2** (`PhysicsQuickBench` фазова розбивка `Broadphase` / `Collide` / `Solve` → Blood `broadphase-core`, опційно `Solve` на сервері) та збірка Linux `.so` + живий canary.

---

## Результати Пункту 2 + Пункту 3 (Physics + Broadphase + EntityLookup, Blood physics-core ABI 1)

Пункт 2 (`PhysicsQuickBench` фазова розбивка `Broadphase` / `Collide` / `Solve` → Blood
`broadphase-core` + `physics-core`) і Пункт 3 (`EntityLookup` static broadphase) виконано
100% server-only: Blood-пакет `Tools/native/physics-core/` (`ABI_VERSION = 1`, Blood `0.0.23`,
`--release --opt 3`), інтеграція в `Robust.Server` через `CVar.SERVERONLY`, `0` `unsafe`-блоків
у C# і `0` змін `public`/`protected` API у `Robust.Shared` (лише `internal` хуки через
`InternalsVisibleTo("Robust.Server")`). Жодних змін `[NetSerializable]`, мережевих повідомлень
чи клієнтського prediction.

### Прогресія Phase 0 → Phase 0b → Phase 1A → Phase 2B-opt

| Метрика | Phase 0 | Phase 0b | Phase 1A / mode 0 | Phase 2B-opt |
|---|---:|---:|---:|---:|
| `20 Hz / 2 sub / 6t` total | `4 120.5 us / 135 472 B/t` | — | `3 455.1 us / 11 957 B/t` | **`2 285.0 us / 5 322 B/t`** (mode 2, **`1.80×` vs Phase 0**, **`−96.1%` alloc**) |
| `30 Hz / 1 sub / 6t` total | `1 870.1 us / 68 055 B/t` | — | **`970.2 us / 847 B/t`** (mode 0, **`1.93×` vs Phase 0**, **`−98.8%` alloc**) | `1 026.7 us / 10 340 B/t` (mode 2) |
| `Solve.BuildIslands` (`20 Hz / 6t`) | `294.2 us / 111 523 B/t` | — | **`129.1 us / 0 B/t`** (**`2.28×`**, **`−100%` alloc**) | — |
| `Solve.UpdateBodies` (`20 Hz / 6t`) | `1 889.8 us / 25 489 B/t` | — | **`1 309.8 us / 5 412 B/t`** (**`−30.7%` mean**, **`−78.8%` alloc**) | — |
| `EntityLookup DefaultFlags` (`Edible 8m`, 30 q/t) | — | — | `1 671.2 us / 24 384 B/t` | **`924.0–939.3 us / 960 B/t`** (mode 3/2, **`1.78–1.81×`**, **`−96.1%` alloc**) |
| `EntityLookup Combined` (100 q/t) | — | — | `2 204.2 us` | **`1 237.3 us (1.78×)`** mode 3 / **`1 260.4 us (1.75×)`** mode 2 (`3 200 B/t`) |

> Phase 0b був проміжним етапом C#-оптимізацій; окремі заміри Phase 0b не наведені, тому в
> таблиці зафіксовано `—`, а порівняння спирається на збережені Phase 0, Phase 1A (mode 0) і
> Phase 2B-opt.

### Phase 2A — standalone Blood мікробенчмарки (`--release --opt 3`, macOS M1 Pro)

| Бенчмарк | Результат |
|---|---|
| BVH 30k build | `8 145.5 us` |
| BVH single query | `13.522 us/q` |
| BVH 350-query batch | `1t = 847.0 us → 6t = 194.0 us` (`4.37×`) |
| Solver 75 islands / 375 bodies / 124 contacts | `1t = 67.32 us → 6t = 40.38 us` |

### Phase 2B-opt `PHYSICS_COMPARE=1` (`--quick-physics delta`, `warmup=40, iters=120, seed=42`)

#### Isolated `Broadphase.ParallelQuery` (`20 Hz / 2 substeps`)

| Конфіг | mode 0 | mode 3 | mode 2 | mode3 spd | mode2 spd |
|---|---:|---:|---:|---:|---:|
| `6t` mean us | 432.0 | 370.7 | 393.3 | **`1.17×`** | **`1.10×`** |
| `6t` p99 us | 1093.2 | 536.2 | 566.5 | ~`2.04×` | ~`1.93×` |
| `1t` mean us | 448.0 | 383.6 | 355.0 | **`1.17×`** | **`1.26×`** |

#### Isolated `Solve.ParallelMath` (`20 Hz / 2 substeps`)

| Конфіг | mode 0 | mode 3 | mode 2 | mode3 spd | mode2 spd |
|---|---:|---:|---:|---:|---:|
| `6t` mean us | 172.4 | 210.3 | 242.0 | `0.82×` | `0.71×` |
| `1t` mean us | 174.5 | 281.9 | 333.8 | `0.62×` | `0.52×` |

#### Full Tick (`warmup=40, iters=120`)

| Конфіг | mode 0 | mode 3 | mode 2 | mode 1 |
|---|---:|---:|---:|---:|
| `20 Hz / 2 substeps / 6t` total mean us | `3 455.1` | `2 835.1` | **`2 285.0`** (`1.51×`) | `2 957.5` |
| `20 Hz` alloc B/t | `11 957` | `48 427` | **`5 322`** | `4 343` |
| `30 Hz / 1 substep / 6t` total mean us | **`970.2`** | `1 007.1` | `1 026.7` | `1 229.3` |
| `30 Hz` alloc B/t | `847` | `55 405` | `10 340` | `2 241` |

#### Scenario B `EntityLookup (100 q/t)`

| Категорія | mode 0 us | mode 3 us | mode 2 us | mode 1 us |
|---|---:|---:|---:|---:|
| Untyped `0.6m` `Dynamic/Static/Approx` | 103.8 | 57.5 | 63.2 | 152.6 |
| Faction `8m` `Uncontained` | 429.2 | 255.8 | 257.9 | 273.2 |
| Edible `8m All` | 1 671.2 | 924.0 | 939.3 | 2 153.5 |
| **Combined** | **2 204.2** | **1 237.3** (`1.78×`) | **1 260.4** (`1.75×`) | 2 579.3 |

Хіти ідентичні в усіх режимах: `18 960 / 5 640 / 54 480`, алокації Combined `3 200 B/t`.

### Shadow-паритет, тести та збірка

- Broadphase: **`186 025`** перевірок (`111 700` @ 20 Hz + `48 325` @ 30 Hz + `26 000`
  Scenario B), **`0` mismatches**.
- Solver: **`35 655`** островів (`25 069` @ 20 Hz + `10 586` @ 30 Hz), **`0` mismatches**
  (`MaxPosDiff=7.451E-009`, `MaxAngleDiff=1.192E-007`, `MaxVelDiff=3.353E-008`,
  `MaxImpulseDiff=7.739E-008`).
- `blood test . --release`: `8/8 passed`; `python3 tests/physics_stress.py libphysics_core.dylib`:
  `ALL PHYSICS STRESS TESTS PASSED`.
- `Content.IntegrationTests` (`PhysicsNativeParityTest`, `TestStaticAnchorPrototypes`,
  `TestDeleteThrownItem`): **`8/8 passed`**, `0` errors, `0` нових warnings у змінених файлах.
- Guards: **`0` `unsafe`**, **`0` змін `public`/`protected` API у `Robust.Shared`**.
- `PHYSICS_COMPARE=1`: exit `0`, full tick / Scenario B / isolated comparisons відтворені.

### Як перевірити конфігурацію фізики

Початкова конфігурація — `broadphase_native = 0`, `solver_native = 0`.
Ізольовані заміри показали виграш для BVH, але комбінацію `2/0` у наведеній серії
не вимірювали. На 30 Гц у режимі `2/2` середній час повного тіку фізики зріс
із 970,2 до 1026,7 мкс. Оновлений `PhysicsQuickBench` окремо перевіряє `2/0`
і `2/2` на 20, 30 і 45 Гц. Перед увімкненням потрібні нові заміри на цільовій мапі
з контролем p99 та кількості переходів на C#.

### Фінальна кумулятивна проєкція бюджету тіку на `32p / 38.5 хв`

Від живого прод-знімка `27.34 ms/t` baseline (`32p`, `38.5 хв`, `20 Hz` з лагом до `19.68 Hz`),
після всього server-only стеку оптимізацій (`#1452+#1456+#1458+#1460+#1463+#1468` + NPC-тріада
+ Пункт 2/3 Physics/Broadphase/EntityLookup):

| Тікрейт | Бюджет | Проєкція `mean` | Коментар |
|---|---:|---:|---|
| `20 Hz` (`2 substeps` фізики зараз) | `50.0 ms` | **`~16.5–18.8 ms/t`** | Екстраполяція до живого A/B-заміру на проді |
| `30 Hz` (`1 substep`) | `33.3 ms` | **`~13.5–15.8 ms/t`** | `2 -> 1` substep фізики + стек оптимізацій |
| `45 Hz` | `22.2 ms` | **`~12.0–14.5 ms/t`** | Гіпотеза, бюджет 22,2 мс потребує вимірювання p95 і p99 |

Для перевірки повторити на однаковому Linux-сервері серії при 20, 30 і 45 Гц з тією самою
мапою, кількістю клієнтів і NPC, рухом через шлюзи, пожежею та розгерметизацією.
Порівняти C# і кожне ввімкнене ядро за фактичним тікрейтом, p50/p95/p99, часткою тіків
поза бюджетом, використанням CPU, пам’яті та кількістю переходів на резервний шлях.
Окремо перевірити підключення звичайного клієнта і оновлення PVS після повторного входу.

**Статус roadmap:** усі **7 напрямів оптимізацій** (`#1452` + `RT#3`, `#1456`, `#1458`,
`#1460`, `#1463`, `#1468`, Physics + `physics-core`) виконані й локально верифіковані
(`0` shadow mismatches, `8/8` integration tests, `0 unsafe`, `0` змін `public`/`protected` API
у `Robust.Shared`). Далі: локальний дим-тест сервер + 1 клієнт, потім збірка Linux Ubuntu 22.04
`.so` та живий canary `20 Hz` vs `30 Hz` (та опційний адаптивний храповик `45 → 35 → 30 Hz`).
