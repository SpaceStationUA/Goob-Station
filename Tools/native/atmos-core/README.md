# atmos_core (Blood)

Нативне ядро симуляції атмосфери (`AtmosphereSystem` + `TemperatureSystem`, Фаза 1).

## Поточний стан (ABI 1, 2026-12-25, Blood 0.0.23)

`atmos_core` реалізує експериментальний cutover-шлях (`atmos.native = 2`), shadow-перевірку
(`atmos.native = 1`) і чистий C# SoA-контроль (`atmos.native = 3`). Режим `atmos.native = 0`
залишається незмінним baseline за замовчуванням. Усі зміни є 100% server-only: без `unsafe`-блоків
у C# і без правок у `RobustToolbox/`, `Content.Shared/`, `Content.Server/Content.Server.csproj`,
`Tools/native/pvs-core/`, `Tools/native/power-core/` та `Content.Server/Power/`.

Склад пакета (`Tools/native/atmos-core/`):
- `package.blood` — маніфест Blood-пакета (`ffi: Ffi { symbols: ["atmos_core_*"] }`).
- `abi.blood` — контракт C ABI (`ABI_VERSION = 1`), прапорець `TICK_FLAG_VALIDATE_INDICES = 1`, константи `GAS_COUNT = 14`, `GAS_STRIDE = 16` і структури `RawDeltaPressureEntry` (36 Б), `RawDeltaPressureOut` (12 Б), `RawDeltaPressureArgs` (48 Б), `RawReactionHeader` (16 Б), `RawLindaArgs` (216 Б), `RawMonstermosArgs` (168 Б).
- `solver.blood` — батч-ядра:
  - `delta_pressure_impl` — масова оцінка `DeltaPressure`-сутностей із валідацією заголовка та індексів (`TICK_FLAG_VALIDATE_INDICES`);
  - `linda_step_impl` — обробка активних тайлів LINDA (архівування, `share_tiles`, `temperature_share`, union-find excited groups, pre-filter динамічних реакцій);
  - `equalize_zone_impl` — `Monstermos EqualizePressureInZone` для зон до `200` тайлів (fast-pass `heapsort_by_delta`, slow-pass BFS, `finalize_tile_rec`).
- `export.blood` — експортовані C ABI символи `atmos_core_delta_pressure`, `atmos_core_linda_step`, `atmos_core_equalize_zone` (`atmos_core_abi_version` у `abi.blood`).
- `solver_tests.blood` — модульні тести Blood (`blood test --release`: `4/4 passed`).
- `tests/atmos_stress.py` — ABI/layout-перевірки, паритет `flags=0` vs `flags=1`, конкурентні запуски `8×50` (`enter=False/True`).

C#-інтеграція (`Content.Server/Atmos/` і `Content.Server/Temperature/`):
- `AtmosNativeCVars.cs` — `atmos.native` (`0|1|2|3`, default `0`) та `atmos.native_lib` (також підтримується env `ATMOS_CORE_LIB`).
- `AtmosSoA.cs` — SoA-буфери та структури, сумісні з C ABI (`<WarningsAsErrors>RA0032;nullable</WarningsAsErrors>` збережено: усі доступи до `TileAtmosphere`, `GridAtmosphereComponent` і `GasMixture.Moles` лишаються у `partial class AtmosphereSystem`).
- `AtmosSoASolver.cs` — C# SoA-контроль (`atmos.native = 3`), який повторює `solver.blood`.
- `EntitySystems/AtmosphereSystem.Native.cs` — завантажувач з перевіркою ABI та fallback на baseline, shadow-перевірки (`LINDA`, `Monstermos`, `DeltaPressure`), синхронізація `entries[i].IsTakingDamage` у `FillDeltaPressureTiles`, пакування/скатер SoA-буферів.
- `TileAtmosphere.cs`, `Components/GridAtmosphereComponent.cs` — службові поля кешу/слотів (`NativeSlot`, `NativeStamp`, `BurntDecalCount`, `DeltaPressureCacheDirty`, `DeltaPressureCache`).
- Zero-alloc швидкі шляхи в `AtmosphereSystem.{CVars,Gases,Processing,API,Monstermos,Hotspot}.cs`, трубних девайсах (`GasVentPumpSystem`, `GasVentScrubberSystem`, `GasPassiveVentSystem`, `GasPressurePumpSystem`, `GasVolumePumpSystem`) та `Content.Server/Temperature/Systems/TemperatureSystem.cs` (пропуск нульової зміни температури / рівноваги).
- Сумісність зі специфікою форку збережено: Pirate MultiZ (`_zAtmosVerticalTransferTileRefs`) та динамічні `_gasReactions`.

> **Увага щодо Linux:** на цьому macOS-хості немає Ubuntu 22.04 sysroot, тому Linux-бібліотека
> `libatmos_core.so` наразі **не зібрана**. Перед увімкненням `atmos.native = 2` (або `1`) на
> Linux її потрібно зібрати крос-компіляцією з Ubuntu 22.04 sysroot (див. розділ нижче). Без
> бібліотеки сервер працює на C# baseline (`atmos.native = 0`, або автоматичний fallback).

## C ABI

```c
uint32_t atmos_core_abi_version(void);             // == 1
int32_t atmos_core_delta_pressure(const RawDeltaPressureArgs *args); // 0 = ok, -1 = invalid args
int32_t atmos_core_linda_step(const RawLindaArgs *args);             // 0 = ok, -1 = invalid args
int32_t atmos_core_equalize_zone(const RawMonstermosArgs *args);     // 0 = ok, -1 = invalid args
```

При поверненні `-1` мутації стану не виконуються.

## Швидкість (same-process `ATMOS_COMPARE=1`, фінальний білд, 2026-12-25)

`AtmosQuickBench`, Release, macOS M1 Pro, `ATMOS_PARALLEL=8`, `dt=0.05s`, `iters=200`,
`stressIters=120`, `warmup=40`, `libatmos_core.dylib` (`--release --opt 3`). Час у мікросекундах (`us`).

**`delta`** (`Maps/_Goobstation/delta.yml`, exit 0):

| Режим | E2E mean | E2E p99 | E2E max | KB/t | Dev | Act | DP | Eq | Exp | BrMean / BrP99 | FiMean / FiP99 | Ticks>3ms (S/B/F) |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| `0 base` | 974.1 | 13207.9 | 18587.0 | 88.4 | 2800.4 | 1340.4 | 740.3 | 652.1 | 599.2 | 476.4 / 3010.9 | 919.2 / 7527.2 | 3 / 2 / 10 |
| `3 C# SoA+Fast` | 378.7 | 2778.1 | 3419.2 | 4.5 | 1446.9 | 844.4 | 277.7 | 120.3 | 341.8 | 280.6 / 2080.3 | 495.8 / 3565.9 | 1 / 0 / 2 |
| `2 Blood SoA+Fast` | **377.7** | 3001.0 | 20007.3 | **4.4** | **1042.9** | **701.8** | 296.1 | **79.5** | 354.9 | **209.1 / 1542.7** | **419.7** / 9134.3 | 1 / 0 / 2 |
| `1 Shadow` | 427.0 | 3351.3 | 9128.8 | 96.4 | 1266.7 | 509.9 | 1070.0 | 94.3 | 1863.0 | 237.6 / 1374.1 | 346.3 / 3950.2 | 1 / 0 / 2 |

Shadow-паритет: `checks=256, mismatch=0, maxDiff=0.00195312, fallbacks=0`. Backend counters: `native(L=57, M=147, DP=57)`, `csharpSoA(L=55, M=152, DP=56)`.

**`box`** (`Maps/_Goobstation/box.yml`, exit 0):

| Режим | E2E mean | E2E p99 | E2E max | KB/t | Dev | Act | DP | Eq | Exp | BrMean / BrP99 | FiMean / FiP99 | Ticks>3ms (S/B/F) |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| `0 base` | 816.3 | 13823.0 | 18134.0 | 75.9 | 1860.6 | 1340.2 | 587.4 | 538.5 | 337.5 | 724.2 / 5215.0 | 1076.2 / 4210.7 | 12 / 12 / 20 |
| `3 C# SoA+Fast` | 370.0 | 2798.3 | 8934.5 | 1.4 | 1756.9 | 826.5 | 249.3 | 101.1 | 207.1 | 211.3 / 1761.8 | 797.7 / 9743.9 | 1 / 0 / 6 |
| `2 Blood SoA+Fast` | 549.6\* | 3471.3 | 28661.7 | **1.2** | **1261.8** | 983.3 | 533.9 | **84.7** | 421.1 | **145.2 / 1336.6** | **443.4 / 1956.4** | 2 / 0 / 1 |
| `1 Shadow` | 384.5 | 1319.3 | 18246.2 | 76.2 | 914.4 | 382.9 | 680.0 | 61.6 | 172.4 | 313.0 / 3832.7 | 506.4 / 5328.5 | 0 / 1 / 3 |

\*У фінальному прогоні `box` у режимі `2 Blood` був одиничний OS-сплеск (`E2E max=28661.7 us`, `DP max=4453.8 us`, `Exp max=2400.8 us`). У попередньому чистому прогоні до sync-фіксу `DeltaPressure` режим `2 Blood` давав `E2E mean=276.5 us (2.89x)`, `p99=1181.9 us (13.59x)`, `BrMean=139.6 us (4.92x)`, `FiMean=352.1 us (3.73x)`.

Shadow-паритет: `checks=345, mismatch=0, maxDiff=0.00585938, fallbacks=0`. Backend counters: `native(L=58, M=198, DP=56)`, `csharpSoA(L=57, M=203, DP=56)`.

**`saltern`** (`Maps/_Pirate/saltern.yml`, exit 0):

| Режим | E2E mean | E2E p99 | E2E max | KB/t | Dev | Act | DP | Eq | Exp | BrMean / BrP99 | FiMean / FiP99 | Ticks>3ms (S/B/F) |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| `0 base` | 328.4 | 1732.1 | 7133.2 | 31.2 | 1570.5 | 571.6 | 343.2 | 196.2 | 502.6 | 355.3 / 1843.4 | 582.2 / 3549.8 | 1 / 1 / 3 |
| `3 C# SoA+Fast` | 203.4 | 2055.3 | 8446.5 | 2.0 | 663.6 | 103.9 | 123.7 | 27.3 | 121.9 | 162.5 / 1053.8 | 404.3 / 7768.8 | 0 / 0 / 2 |
| `2 Blood SoA+Fast` | **115.9** | **437.4** | 7688.5 | **1.9** | **462.1** | **61.9** | **94.2** | **19.8** | **115.9** | **94.6 / 819.3** | **220.6 / 1565.6** | 0 / 0 / 1 |
| `1 Shadow` | 148.5 | 1985.0 | 3216.2 | 34.2 | 494.3 | 67.8 | 347.0 | 19.9 | 146.7 | 190.7 / 3068.5 | 193.1 / 1087.5 | 0 / 0 / 0 |

Shadow-паритет: `checks=213, mismatch=0, maxDiff=0.00390625, fallbacks=0`. Backend counters: `native(L=56, M=101, DP=56)`, `csharpSoA(L=57, M=101, DP=56)`.

## Команди

```sh
cd Tools/native/atmos-core

export PATH="$HOME/.blood/bin:$PATH"
export BLOOD_CC=/opt/homebrew/opt/llvm@20/bin/clang # macOS; на Linux не потрібно

blood check
blood test --release

# Збірка release cdylib + C-заголовка
blood build atmos_core --release --opt 3 --emit cdylib --emit-header atmos_core.h -o libatmos_core.dylib

# ABI, паритет flags=0/1, валідація без мутацій та конкурентність 8x50
python3 tests/atmos_stress.py libatmos_core.dylib

# C# інтеграційні тести (67 тестів з фільтром Atmos)
cd ../../..
dotnet build Content.Benchmarks/Content.Benchmarks.csproj -c Release
ATMOS_CORE_LIB="$PWD/Tools/native/atmos-core/libatmos_core.dylib" \
  dotnet test Content.IntegrationTests/Content.IntegrationTests.csproj -c Release \
  --filter "FullyQualifiedName~Atmos"

# Same-process порівняння режимів 0/3/2/1 (box | saltern | delta)
ATMOS_COMPARE=1 ATMOS_PARALLEL=8 ATMOS_CORE_LIB="$PWD/Tools/native/atmos-core/libatmos_core.dylib" \
  dotnet run -c Release --no-build --project Content.Benchmarks -- --quick-atmos delta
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
  blood build atmos_core --release --opt 3 --emit cdylib --emit-header atmos_core.h \
  --target x86_64-unknown-linux-gnu -o libatmos_core.so
```

## Особливості паритету з baseline

1. **`DeltaPressure` пари напрямків (`AtmosphereSystem.DeltaPressure.cs:79-83`)**: baseline порівнює пари `0 vs 2` і `1 vs 3` (замість протилежних `0 vs 1` / `2 vs 3`). Цю поведінку навмисно збережено bit-for-bit у `solver.blood` і `AtmosSoASolver.cs`.
2. **Нічийні зони `Monstermos`**: `Array.Sort` (IntroSort) і `heapsort_by_delta` можуть по-різному розв'язувати рівні `MoleDelta`, утворюючи різні fast-pass DAG і точки розриву циклів у `FinalizeEq` (на 25-тайловому однаковому кластері `box` baseline обнуляв `slot[1]` при незмінній сумі зони `33263.8477`, тоді як Blood зводив його до середнього `166.319092`). У shadow-режимі для таких зон перевіряється строга консервація маси, по-газових молів і енергії зони та фізичні межі тайлів (`finite`, `>= 0`, `temp in [minPre, maxPre]`).
3. **`AirArchived.Immutable == false`**: `Archive()` у baseline створює `new GasMixture(tile.Air)`, який не копіює прапорець `Immutable`, тому `temperature_share` передає `is_space = false` (узгоджено в `solver.blood` і `AtmosSoASolver.cs`).
4. **Linux `libatmos_core.so`**: ще не зібрано на macOS-хості через відсутність Ubuntu 22.04 sysroot.
5. **Типовий режим**: `atmos.native = 0` лишається незмінним baseline.
