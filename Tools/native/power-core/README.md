# power_core (Blood)

Нативне ядро розрахунку електромереж Pow3r (`PowerNetSystem`, див. `docs/design/blood-next-powernet.md`).

## Поточний стан (ABI 1, 2026-12-25, Blood 0.0.23)

`power_core` реалізує експериментальний cutover-шлях (`power.native = 2`), shadow-перевірку
(`power.native = 1`) і чесний C# SoA-контроль (`power.native = 3`). Режим `power.native = 0`
залишається незмінним baseline за замовчуванням (`BatteryRampPegSolver` + повні ECS-скани).

Склад пакета (`Tools/native/power-core/`):
- `package.blood` — маніфест Blood-пакета (`ffi: Ffi { symbols: ["power_core_*"] }`, без додаткових залежностей від libc/libm, бо `std.f32.pow` та `std.f32.is_finite` беруться зі stdlib Blood).
- `abi.blood` — контракт C ABI (`ABI_VERSION = 1`), прапорець `TICK_FLAG_VALIDATE_INDICES = 1` та структури `RawActiveNet` (36 Б), `RawSupply` (36 Б), `RawBattery` (64 Б), `RawNetworkStats` (12 Б), `RawPowerTickArgs` (208 Б).
- `solver.blood` — `power_tick_impl`:
  - `validate_header` (O(1) перевірка вказівників і `frame_time > 0 && is_finite`, виконується щоразу);
  - `validate_indices` (перевірка меж alive-списків, `active_nets` і CSR, виконується лише коли встановлено `TICK_FLAG_VALIDATE_INDICES` — після алокації/ресайзу, перебудови alive-списків або перебудови топології, а також у shadow-режимі);
  - нуль мутацій стану при поверненні `-1`;
  - Pass 1 (збереження попередніх значень і очищення не-paused навантажень/генераторів), Pass 2 (обхід **лише непорожніх** мереж у порядку шарів `GroupedNets`), Pass 3 (`ClearBatteries`, `UpdateRampPositions` із кешем `std.f32.pow` та емісія компактних dirty-списків змінених `load` і `battery`).
- `export.blood` — експортовані C ABI символи `power_core_abi_version` та `power_core_tick`.
- `solver_tests.blood` — модульні тести Blood (`blood test --release`: 4/4).
- `tests/power_stress.py` — ABI/layout-перевірки, surplus/brownout/2-layer/self-loop, `validation` без мутацій, паритет `flags=0` vs `flags=1`, конкурентні запуски `8×50` (`enter=False/True`).

C#-інтеграція (`Content.Server/Power/`, без `unsafe` блоків і без правок у `RobustToolbox/`, `Content.Shared/`, `Content.Server.csproj`, `Tools/native/pvs-core/`):
- `PowerNativeCVars.cs` — `power.native` (`0|1|2|3`, default `0`) та `power.native_lib` (обидва `CVar.SERVERONLY`).
- `Pow3r/PowerSoA.cs` — POH-запінені масиви (`GC.AllocateArray<T>(cap, pinned: true)`), кешовані `ulong`-вказівники, active-only CSR (пропускає ~95.5% порожніх мереж), дедупліковані черги dirty-змін з C#-сеттерів і прапорець `IndicesValidated`.
- `Pow3r/PowerSoASolver.cs` — точний C# SoA-контроль (`power.native = 3`), який повторює `solver.blood` операція-в-операцію.
- `EntitySystems/PowerNetSystem.Native.cs` — завантажувач з перевіркою ABI, fallback на C# baseline при помилці/відсутності бібліотеки, `UpdateApcPowerReceiverDirty` (кешований `_internalBatReceivers` для Pass A + dirty-список для Pass B), `UpdatePowerConsumerDirty`, `UpdateNetworkBatteryDirty` та shadow-перевірка з допуском і трекінгом `maxDiff`.
- `EntitySystems/BatterySystem.cs` — при `power.native != 0` використовується кешований список `_syncBatteries` (власник `BatteryComponent`, інкрементує `BatteryTopologyVersion` для `PowerNetSystem`) і швидкі inline `PreSync`/`PostSync` із пропусканням `SetCharge`, коли `ChargeRate == 0f` і clamped-заряд не змінився.

> **Увага щодо Linux:** на цьому macOS-хості немає Ubuntu 22.04 sysroot, тому Linux-бібліотека
> `libpower_core.so` наразі **не зібрана**. Перед увімкненням `power.native = 2` (або `1`) на
> Linux її потрібно зібрати крос-компіляцією з Ubuntu 22.04 sysroot (див. розділ нижче). Без
> бібліотеки сервер залишається на C# baseline (`power.native = 0`, або fallback при `power.native = 2`).

## C ABI

```c
uint32_t power_core_abi_version(void); // == 1
int32_t power_core_tick(const RawPowerTickArgs *args); // 0 = ok, -1 = invalid args (zero mutations)
```

`RawPowerTickArgs.flags`: біт `0` (`TICK_FLAG_VALIDATE_INDICES = 1`) вмикає повну перевірку
індексів `alive_*`, `active_nets` та `csr_*`. `PowerSoA` скидає `IndicesValidated = false` при
будь-якому рості масивів, перебудові alive-списків або зміні топології; `TryRunBloodSolver`
ставить `IndicesValidated = true` лише після `rc == 0`, а `RunShadowTick` завжди передає
`forceValidate: true`.

## Швидкість (same-process `POWER_COMPARE=1`, 2026-12-25)

`PowerQuickBench`, Release, macOS M1 Pro, `POWER_PARALLEL=8`, `dt=0.05s`, `iters=400`,
`churnIters=200`, `warmup=50`, `libpower_core.dylib` зібрана з `--release --opt 3`.
Усі 5 режимів проганяються послідовно в одному процесі на одній завантаженій карті.

**`box`** (`3825 nets / 188 active`, `3008 loads`, `267 supplies`, `147 batteries`, `16 ApcBat`):

| Режим | Steady E2E | Solver | Pre+Post | UpdApc | Steady alloc | Churn E2E | Churn 7-Ph | Прискорення (Stdy / Chrn) |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| `0 base par=8` | 718.3 us | 326.4 us | 87.4 us | 278.1 us | 0.24 KB | 836.3 us | 775.2 us | 1.00x / 1.00x |
| `0 base serial` | 773.5 us | 455.2 us | 77.4 us | 232.7 us | 0.23 KB | 1067.7 us | 1122.0 us | 0.93x / 0.78x |
| `3 C# SoA+Dirty` | 37.2 us | 24.9 us | 9.7 us | 2.1 us | 0.00 KB | **147.2 us** | 140.0 us | 19.31x / **5.68x** |
| `2 Blood SoA+Dirty` | **35.0 us** | **24.0 us** | **9.3 us** | **2.0 us** | 0.03 KB | 162.1 us | **136.8 us** | **20.50x** / 5.16x |
| `1 Shadow 50/50` | 478.0 us | 289.1 us | 10.9 us | 76.9 us | 0.23 KB | 372.4 us | 336.6 us | 1.50x / 2.25x |

**`saltern`** (`1655 nets / 103 active`, `1585 loads`, `136 supplies`, `74 batteries`, `20 ApcBat`):

| Режим | Steady E2E | Solver | Pre+Post | UpdApc | Steady alloc | Churn E2E | Churn 7-Ph | Прискорення (Stdy / Chrn) |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| `0 base par=8` | 463.9 us | 186.2 us | 43.4 us | 181.5 us | 0.24 KB | 713.7 us | 725.9 us | 1.00x / 1.00x |
| `0 base serial` | 460.5 us | 237.6 us | 43.7 us | 180.1 us | 0.23 KB | 627.1 us | 652.3 us | 1.01x / 1.14x |
| `3 C# SoA+Dirty` | 34.5 us | 18.3 us | 10.6 us | 4.7 us | 0.00 KB | 164.7 us | 186.0 us | 13.45x / 4.33x |
| `2 Blood SoA+Dirty` | **27.1 us** | **12.8 us** | **9.9 us** | **4.5 us** | **0.00 KB** | **155.9 us** | **168.7 us** | **17.10x / 4.58x** |
| `1 Shadow 50/50` | 431.8 us | 241.6 us | 16.7 us | 185.2 us | 0.23 KB | 656.8 us | 591.8 us | 1.07x / 1.09x |

**`delta`** (`5337 nets / 282 active`, `4075 loads`, `265 supplies`, `250 batteries`, `22 ApcBat`):

| Режим | Steady E2E | Solver | Pre+Post | UpdApc | Steady alloc | Churn E2E | Churn 7-Ph | Прискорення (Stdy / Chrn) |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| `0 base par=8` | 903.5 us | 402.8 us | 117.9 us | 300.1 us | 0.24 KB | 1074.5 us | 1045.9 us | 1.00x / 1.00x |
| `0 base serial` | 1043.4 us | 699.8 us | 57.4 us | 214.3 us | 0.23 KB | 1131.2 us | 996.0 us | 0.87x / 0.95x |
| `3 C# SoA+Dirty` | **36.3 us** | **29.7 us** | **4.4 us** | 2.2 us | **0.00 KB** | **108.7 us** | **86.9 us** | **24.92x / 9.89x** |
| `2 Blood SoA+Dirty` | 37.9 us | 32.1 us | 4.5 us | **1.8 us** | **0.00 KB** | 112.1 us | 92.1 us | 23.85x / 9.59x |
| `1 Shadow 50/50` | 329.9 us | 313.8 us | 11.2 us | 70.3 us | 0.23 KB | 375.5 us | 432.2 us | 2.74x / 2.86x |

Shadow-паритет на всіх трьох картах: **3 780 / 3 780 перевірок**, `mismatches = 0`, **`maxDiff = 0`** (побітовий IEEE-754 збіг), `fallbacks = 0`.

Основна частина виграшу (~13.5–25x steady, ~4.3–9.9x churn) походить від SoA/CSR (пропуск ~95.5% порожніх мереж), dirty-списків і кешованих списків синхронізації батарей. Між Blood `--release --opt 3` і RyuJIT C# SoA результати практично рівні (Blood швидший на `saltern` і `box` steady, C# трохи швидший на `delta`), бо після відсікання порожніх мереж і ECS-сканів солверу лишається всього 13–32 us однопотокової роботи.

## Команди

```sh
cd Tools/native/power-core

export PATH="$HOME/.blood/bin:$PATH"
export BLOOD_CC=/opt/homebrew/opt/llvm@20/bin/clang # macOS; на Linux не потрібно

blood check
blood test --release

# Збірка release cdylib + C-заголовка
blood build power_core --release --opt 3 --emit cdylib --emit-header power_core.h -o libpower_core.dylib

# ABI, паритет, валідація без мутацій, flags=0/1 та конкурентність 8x50
python3 tests/power_stress.py libpower_core.dylib

# C# інтеграційні тести (PowerTest, PowerStateTest, PowerNativeTest — 22 тести)
cd ../../..
POWER_CORE_LIB="$PWD/Tools/native/power-core/libpower_core.dylib" \
  dotnet test Content.IntegrationTests/Content.IntegrationTests.csproj -c Release \
  --no-build --filter "FullyQualifiedName~Content.IntegrationTests.Tests.Power.PowerTest|FullyQualifiedName~Content.IntegrationTests.Tests.Power.PowerStateTest|FullyQualifiedName~Content.IntegrationTests.Tests.Power.PowerNativeTest"

# Same-process порівняння всіх 5 режимів на одній карті (box | saltern | delta)
POWER_COMPARE=1 POWER_PARALLEL=8 POWER_CORE_LIB="$PWD/Tools/native/power-core/libpower_core.dylib" \
  dotnet run -c Release --no-build --project Content.Benchmarks -- --quick-power box
```

### Збірка Linux x86_64 `.so`

Потрібен Ubuntu 22.04 sysroot (на macOS-хості його немає), як і для `Tools/native/pvs-core`:

```sh
cat > /tmp/blood-linux-clang.sh <<'SH'
#!/bin/sh
exec /opt/homebrew/opt/llvm@20/bin/clang --sysroot=/path/to/ubuntu2204-sysroot "$@"
SH
chmod +x /tmp/blood-linux-clang.sh

BLOOD_CC=/tmp/blood-linux-clang.sh \
  blood build power_core --release --opt 3 --emit cdylib --emit-header power_core.h \
  --target x86_64-unknown-linux-gnu -o libpower_core.so
```

## Потокобезпечність

`power_core_abi_version` і `power_core_tick` не мають глобального mutable-стану; `power_stress.py` перевіряє `8×50` паралельних викликів із незалежними буферами (з `blood_thread_enter`/`leave` і без). У `PowerNetSystem` солвер викликається з головного ігрового потоку, а `lock` потрібен лише для одноразового завантаження бібліотеки.

## Обмеження

- `power.native = 0` лишається типовим шляхом; `power.native = 2` і `power.native = 3` — експериментальні CVar-и для тестування та подальшого рев'ю.
- Linux `libpower_core.so` ще не зібрано через відсутність Ubuntu 22.04 sysroot на macOS-хості.
- Під час churn основні ~57–84% часу (`50–142 us`) і ~54–56 KB/tick алокацій лишаються в C# `PowerChangedEvent` / `Dirty(...)` для сутностей, що реально перемикаються.
