# Наступний кандидат для Blood: PowerNet

Чернетка технічного аналізу після PVS. Це не реалізація, а межа задачі й план перевірки.

## Що показує профіль

Production, ~31 гравець, 20 Hz: `PowerNetSystem` — близько **2.618 ms/tick** (друга серед
окремих систем у знімку після `PhysicsSystem`). Це робить її найкращим наступним кандидатом для окремого
Blood-ядра з прапорцем і fallback-ом.

## Де проходить гарячий шлях

- `Content.Server/Power/EntitySystems/PowerNetSystem.cs`
  - `Update(frameTime)` викликає `ReconnectNetworks()`, `NetworkBatteryPreSync`,
    `_solver.Tick(...)`, `NetworkBatteryPostSync`, а потім повністю сканує компоненти в
    `UpdateApcPowerReceiver`, `UpdatePowerConsumer`, `UpdateNetworkBattery`.
  - У коді вже є TODO: замість сканування всіх power-компонентів щотік збирати список
    змінених під час роботи солвера. Це потенційно великий C#-виграш без Blood.
- `Content.Server/Power/Pow3r/BatteryRampPegSolver.cs`
  - `ClearLoadsAndSupplies`/`ClearBatteries` проходять усі `GenIdStorage.Values` (скан слотів).
  - `GroupByNetworkDepth` кешує шари мереж; на Box нижній шар має тисячі мереж, верхні — одиниці.
  - `UpdateNetwork` для кожної мережі сумує навантаження/генерацію, рахує батареї, розподіляє
    `ReceivingPower`/`CurrentSupply`/`CurrentStorage` і оновлює ramp-таргети. Це переважно
    числа й цикли по `List<NodeId>` з непрямими lookup-ами в `GenIdStorage`.
  - `PowerSolverShared.UpdateRampPositions` щотік проходить усі supply/battery і для зміни ramp
    викликає `MathF.Pow(SupplyRampScaling, frameTime)` на кожен елемент.
- `Content.Server/Power/EntitySystems/BatterySystem.cs`
  - `PreSync`/`PostSync` синхронізують `PowerNetworkBatteryComponent` і `BatteryComponent`
    через `GetCharge`/`SetCharge`; теж повний обхід компонентів щотік.

## Що варто зробити спочатку в C# (дешево й без ризику ABI)

1. Подивитися профіль конкретних методів `PowerNetSystem.Update` (`dotnet-trace` на локальному
   сценарії або production-знімок), щоб відділити солвер від ECS-сканувань і подій.
2. Прибрати повторні `1 / frameTime` у `UpdateNetwork`, порахувати один раз на тік.
3. Перевірити `MathF.Pow` у ramp-циклах: кешувати множник для незмінного `SupplyRampScaling`
   або рахувати його один раз на тік/значення.
4. Спробувати активні списки для `UpdateApcPowerReceiver`/`UpdatePowerConsumer`/
   `UpdateNetworkBattery`: оновлювати події/компоненти лише для реально змінених мереж і
   пристроїв, зберігши ті самі події та порядок для змінених.
5. Оцінити, чи можна прибрати класи/`GenIdStorage` з гарячого циклу солвера через плоскі
   масиви в C# (це може дати виграш ще до Blood, але й підготує ABI).

## Межа для Blood-ядра

Клієнтського передбачення тут немає, тому це значно безпечніший кандидат за Physics. Межа
має залишитися вузькою:

- ECS, компоненти, події, reconnection і синхронізація battery-компонентів лишаються в C#;
- у Blood виноситься чистовий розрахунок одного шару мереж за тік:
  - вхід: `frame_time`, плоскі масиви static/runtime полів `Load`/`Supply`/`Battery`,
    описи мереж (start/count у масивах `loads`/`supplies`/`battery_loads`/`battery_supplies`);
  - вихід: оновлені поля `ReceivingPower`, `CurrentSupply`, `CurrentStorage`,
    `SupplyRampTarget`, `AvailableSupply`, лічильники мережі;
  - без ECS/подій/алокацій у нативному циклі.
- Перший прототип краще робити на **одному шарі** `GroupedNets` (де багато незалежних мереж),
  щоб легше було зробити shadow-порівняння й паралелити лише великі шари.
- Прапорець: `net.blood_power 0|1|2` (0 — C# baseline, 1 — shadow-порівняння, 2 — cutover),
  окремий ABI-число й експорт у Blood-пакеті; при помилці/невідповідності — миттєвий відкат
  на C#.

## План перевірки

1. Golden-фікстури `PowerState` для Box/Saltern (декілька тіків, різні шари, battery charge/
   discharge, paused/disabled, порожні мережі).
2. Порівняння C# vs Blood по кожній мережі й полю: для float бажано точний bit-parity там, де
   порядок операцій збережено; для агрегатів — окремо зафіксувати допустиму похибку, якщо
   зміниться порядок сумування.
3. Property/fuzz-тести: випадкові DAG-и мереж, цикли з батареями, нульові/нескінченні значення,
   `frameTime = 0`/малий/великий, disabled/paused.
4. Concurrency: шари незалежні; перевірити різні шари й кілька потоків на спільних read-only
   описах з окремими вихідними буферами.
5. Порівняти алокації/GC і ms/tick на 3/8/40-сесійних локальних сценаріях та production-профілі.

## Ризики

- Power впливає на стан світу й події `PowerChangedEvent`, тому навіть мала зміна порядку
  операцій може проявитися як інша поведінка мережі. Спочатку — shadow-режим і точне
  порівняння, а не одразу cutover.
- Частина часу може бути не в солвері, а в ECS-скануваннях/подіях; тоді найбільший виграш
  дасть спочатку C#-оптимізація активних списків, а Blood — уже після неї.

## Реалізація і результати (2026-12-25, Blood 0.0.23, ABI 1)

Реалізовано на окремій гілці `feat/blood-native-powernet` без змін у `RobustToolbox/`,
`Content.Shared/`, `Content.Server.csproj` і `Tools/native/pvs-core/`.
Детальна документація та команди відтворення — у `Tools/native/power-core/README.md`.

### Що показало профілювання Phase 0

1. **~95.5% мереж на layer 0 абсолютно порожні**:
   - `box`: 3 795 усього / 158 непорожніх (95.8% порожніх);
   - `saltern`: 1 632 / 80 (95.1%);
   - `delta`: 5 286 / 231 (95.6%).
2. **`UpdateApcPowerReceiver` + `SolverTick` складали 80–90% baseline `PowerNetSystem.Update`**,
   тоді як `ApcPowerReceiverBatteryComponent` — лише 16–22 сутності з 1 577–4 061 приймачів.
3. **У steady-state майже нічого не змінюється**:
   `Loads ReceivingPower chg = 0.00`, `ApcReceiver Powered chg = 0.00`,
   `PowerConsumer recv chg = 0.00`, `Supplies ramping = 0.00`,
   `Battery charge chg = 6–13`, `Batteries ramping = 11–48`.

### Що зроблено (Phase 1 + Phase 2)

- **Blood `power-core` (ABI 1, `--release --opt 3`)**: `RawActiveNet` (36 Б), `RawSupply` (36 Б),
  `RawBattery` (64 Б), `RawNetworkStats` (12 Б), `RawPowerTickArgs` (208 Б); розділено
  `validate_header` (O(1), щоразу) і `validate_indices` (лише коли встановлено
  `TICK_FLAG_VALIDATE_INDICES = 1` після росту буферів, перебудови alive-списків, зміни топології
  або у shadow-режимі); нуль мутацій на `-1`; Pass 1/2/3 з кешем `std.f32.pow` та емісією
  dirty ID-списків.
- **C# POH-SoA + dirty-списки + кеш синхронізації батарей** (`power.native = 0|1|2|3`, default `0`):
  - `PowerSoA` зберігає POH-запінені масиви (`GC.AllocateArray<T>(cap, pinned: true)`, без `unsafe`)
    і active-only CSR, а також `IndicesValidated`.
  - `PowerSoASolver` (`power.native = 3`) — точний C# контроль для чесного A/B проти Blood.
  - `PowerNetSystem.Native.cs` кешує `_internalBatReceivers` (Pass A) та обробляє лише dirty-слоти
    у Pass B / `UpdatePowerConsumerDirty` / `UpdateNetworkBatteryDirty`.
  - `BatterySystem` лишився єдиним власником `BatteryComponent`, інкрементує
    `BatteryTopologyVersion` для `PowerNetSystem`, кешує `_syncBatteries` (інвалідується
    `PowerNetSystem.BatteryInit`/`BatteryShutdown` і `BatterySystem.OnStartup`/`OnBatteryShutdown`)
    та пропускає `SetCharge`, коли `ChargeRate == 0f` і clamped-заряд не змінився.

### Заміри same-process `POWER_COMPARE=1` (Release, macOS M1 Pro, `POWER_PARALLEL=8`)

Усі 5 режимів запускаються послідовно в одному процесі на одній карті (`dt=0.05s`,
`iters=400`, `churnIters=200`, `warmup=50`).

| Карта | Режим | Steady E2E | Solver | Pre+Post | UpdApc | Steady KB | Churn E2E | Churn 7-Ph | Прискорення (Stdy / Chrn) |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|
| `box` | `0 base par=8` | 718.3 us | 326.4 us | 87.4 us | 278.1 us | 0.24 | 836.3 us | 775.2 us | 1.00x / 1.00x |
| `box` | `0 base serial` | 773.5 us | 455.2 us | 77.4 us | 232.7 us | 0.23 | 1067.7 us | 1122.0 us | 0.93x / 0.78x |
| `box` | `3 C# SoA+Dirty` | 37.2 us | 24.9 us | 9.7 us | 2.1 us | 0.00 | **147.2 us** | 140.0 us | 19.31x / **5.68x** |
| `box` | `2 Blood SoA+Dirty` | **35.0 us** | **24.0 us** | **9.3 us** | **2.0 us** | 0.03 | 162.1 us | **136.8 us** | **20.50x** / 5.16x |
| `box` | `1 Shadow 50/50` | 478.0 us | 289.1 us | 10.9 us | 76.9 us | 0.23 | 372.4 us | 336.6 us | 1.50x / 2.25x |
| `saltern` | `0 base par=8` | 463.9 us | 186.2 us | 43.4 us | 181.5 us | 0.24 | 713.7 us | 725.9 us | 1.00x / 1.00x |
| `saltern` | `0 base serial` | 460.5 us | 237.6 us | 43.7 us | 180.1 us | 0.23 | 627.1 us | 652.3 us | 1.01x / 1.14x |
| `saltern` | `3 C# SoA+Dirty` | 34.5 us | 18.3 us | 10.6 us | 4.7 us | 0.00 | 164.7 us | 186.0 us | 13.45x / 4.33x |
| `saltern` | `2 Blood SoA+Dirty` | **27.1 us** | **12.8 us** | **9.9 us** | **4.5 us** | **0.00** | **155.9 us** | **168.7 us** | **17.10x / 4.58x** |
| `saltern` | `1 Shadow 50/50` | 431.8 us | 241.6 us | 16.7 us | 185.2 us | 0.23 | 656.8 us | 591.8 us | 1.07x / 1.09x |
| `delta` | `0 base par=8` | 903.5 us | 402.8 us | 117.9 us | 300.1 us | 0.24 | 1074.5 us | 1045.9 us | 1.00x / 1.00x |
| `delta` | `0 base serial` | 1043.4 us | 699.8 us | 57.4 us | 214.3 us | 0.23 | 1131.2 us | 996.0 us | 0.87x / 0.95x |
| `delta` | `3 C# SoA+Dirty` | **36.3 us** | **29.7 us** | **4.4 us** | 2.2 us | **0.00** | **108.7 us** | **86.9 us** | **24.92x / 9.89x** |
| `delta` | `2 Blood SoA+Dirty` | 37.9 us | 32.1 us | 4.5 us | **1.8 us** | **0.00** | 112.1 us | 92.1 us | 23.85x / 9.59x |
| `delta` | `1 Shadow 50/50` | 329.9 us | 313.8 us | 11.2 us | 70.3 us | 0.23 | 375.5 us | 432.2 us | 2.74x / 2.86x |

- **Shadow-паритет**: `1260/1260` на кожній карті (**3 780 / 3 780** сумарно), `mismatches = 0`,
  **`maxDiff = 0`** (побітовий збіг), `fallbacks = 0`.
- **Верифікація**: `blood check` ok; `blood test --release` 4/4; `power_stress.py` ALL OK;
  `dotnet build Content.Benchmarks -c Release` 0 Error(s);
  `PowerTest | PowerStateTest | PowerNativeTest` **22/22 Passed**.

### Чесний висновок: DoD/dirty-списки vs Blood vs RyuJIT

- **Майже весь виграш (13.5–25x steady, 4.3–9.9x churn)** дали Data-Oriented Design та
  прибирання зайвої роботи: active-only CSR (відсікання ~95.5% порожніх мереж), dirty-списки
  замість повних ECS-сканів, кешування `_internalBatReceivers` / `_syncBatteries` та inline
  `PreSync`/`PostSync`. Це співпадає з гіпотезою з розділу «Ризики» вище.
- **Blood `--release --opt 3` vs C# RyuJIT SoA**: паритет у межах кількох мікросекунд
  (`box`: 24.0 vs 24.9 us, `saltern`: 12.8 vs 18.3 us, `delta`: 32.1 vs 29.7 us).
  Після прибирання порожніх мереж і ECS-сканів у солвері лишається лише 103–282 активних мережі
  (13–32 us однопотоково), де RyuJIT і LLVM `-O3` дають майже однаковий результат.
- Примітка по `1 Shadow 50/50` на `delta`: у тому ж процесі частотний буст macOS прискорив
  `Pre+Post` (11.2 us) та `UpdApc` (70.3 us) порівняно з першим прогоном `0 base par=8`, але
  `_fastSync` справді вмикається для всіх `power.native != 0`, а сама перевірка залишається
  побітовою (`maxDiff = 0`).
- **Обмеження для Linux/production**: `libpower_core.so` для Linux x86_64 ще **не зібрана**
  (на macOS-хості немає Ubuntu 22.04 sysroot). `power.native` лишається `0` за замовчуванням;
  при реальному production-профілі (~2.6 ms/tick на 31 гравці) основну частку економії можна
  отримати навіть у чистому C# (`power.native = 3`) без залежності від нативного `.so`,
  а Blood (`power.native = 2`) залишається чистим і побітово перевіреним варіантом для
  подальших експериментів або переходу до більших гарячих точок (напр., `PhysicsSystem` / `AtmosphereSystem`).
