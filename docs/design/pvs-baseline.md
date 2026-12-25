# PVS performance baseline (local, 2026-12-24)

## Мета

Зафіксувати відтворювані локальні цифри вартості PVS-тіка, щоб оцінювати будь-яку оптимізацію
(спільний кеш експорту стану, нативний модуль на Blood/Rust тощо) без реального сервера.

## Середовище

- Apple M1 Pro, 8 ядер (8 logical / 8 physical), macOS Sequoia 15.1 (24B83)
- .NET SDK 10.0.401, runtime .NET 10.0.12 (Arm64 RyuJIT)
- `RobustToolbox` (submodule): commit `0f34dec2069aa8a6c10530dce8061ba16646f345`, версія `297.0.1` (2026-11-30)
- Збірка: Release

## Важливі знахідки про існуючий `PvsBenchmark`

1. `Content.Benchmarks/PvsBenchmark.cs` вантажив `Maps/box.yml`, якої в цьому форку немає.
   Мапа лежить у `Resources/Maps/_Goobstation/box.yml` (і `_Pirate/box.yml`). Шлях виправлено.
2. `MapLoadBenchmark.cs` мав `ParamsSource` на статичному полі (`MapsSource`), через що
   BenchmarkDotNet падав на валідації **всіх** бенчмарків. Тимчасово перероблено на властивість.
3. **Головне:** `AddDummySessions()` створює сесії зі статусом `Connected`, а
   `PvsSystem.GetSessionViewers()` одразу виходить для всього, що не `SessionStatus.InGame`
   (`RobustToolbox/Robust.Server/GameStates/PvsSystem.Chunks.cs:173`). Тому старий BDN-бенчмарк
   фактично не міряв PVS для dummy-сесій — звідси мікросекундні результати
   (`StaticTick` 80 гравців ≈ 0,198 мс).
4. `DummyChannel` пропускає серіалізацію та мережу:
   - `PvsSystem.Serialize.cs:68` — `SerializeDirect` тільки для `Channel is not DummyChannel`;
   - `PvsSystem.Send.cs:39` — Zstd-стиснення й відправка також тільки для не-dummy.
   Тобто навіть виправлений бенчмарк на dummy-сесіях міряє лише планування PVS + `GetEntityState`
   (контентні `ComponentGetState`), без `NetSerializer` і без компресії.

## Швидкий локальний бенч (`PvsQuickBench`)

Щоб не редагувати рушій, у `Content.Benchmarks/PvsQuickBench.cs`:

- сесії після `AddDummySessions` переводяться в `SessionStatus.InGame` через рефлексію на
  внутрішній інтерфейс `Robust.Shared.Player.ICommonSessionInternal.SetStatus`;
- `Content.Benchmarks/Program.cs` має режим `--quick-pvs N` (без BenchmarkDotNet, без окремої збірки);
- сценарій: `Maps/_Goobstation/box.yml`, `MobHuman` у варп-точках, 10 shuffle-тіків;
- `StaticTick` — 30 ітерацій без змін;
- `DirtyTick` — 20 ітерацій, перед кожним тіком через `IEntityManager.Dirty(uid, transform)`
  діряться `TransformComponent` **усіх** сутностей на мапах (окрім коренів мап/грідів):
  49 348–58 348 цілей залежно від кількості гравців;
- алокації міряються `GC.GetTotalAllocatedBytes(true)` навколо `PvsTick`;
- таймер — `Stopwatch` навколо `PvsTick` (паралельні воркери PVS враховуються в wall-time);
- `PVS_QUICK_DEBUG=1` друкує додаткову діагностику.

### Результати (2026-12-24, один локальний прогін)

| Гравців | StaticTick | Static alloc | DirtyTick | Dirty alloc | gen0/тік (dirty) |
|---:|---:|---:|---:|---:|---:|
| 8  | 1,68 мс  | 0,24 МБ | 18,15 мс  | 7,08 МБ  | 1,2  |
| 40 | 6,24 мс  | 1,17 МБ | 108,69 мс | 35,14 МБ | 6,05 |
| 80 | 16,36 мс | 2,35 МБ | 179,00 мс | 66,99 МБ | 11,5 |

### Застереження

- `DirtyTick` — **верхня межа**: щотіка змінюється кожен `TransformComponent` у світі
  (~50 тис.), у грі діряться лише частина сутностей. Навіть 10–15% від цього дають 10–15 мс на 40 гравцях.
- Серіалізація (`NetSerializer`) і Zstd-стиснення **не включені** (dummy-сесії їх пропускають).
  Реальна вартість буде вищою.
- Числа отримані на одному локальному прогоні; можливий шум від GC/паралелізму (короткі виміри).
  Для точних порівнянь краще збільшити кількість ітерацій і повторити кілька разів.

## Висновок

Основна вартість PVS — не планування видимості чанків, а **повторна побудова станів компонентів
для кожної сесії** (`GetEntityState` → контентні `ComponentGetState` → алокації). Множник —
кількість гравців, які бачать сутність. Тому головний кандидат на оптимізацію — спільний експорт
стану сутності один раз за тік + переюзання сесіями (кеш блобів), і лише потім — нативні модулі
на кшталт Blood/Rust для тих частин, що залишаться гарячими.

## Відтворення

```sh
dotnet build Content.Benchmarks/Content.Benchmarks.csproj -c Release
dotnet run -c Release --no-build --project Content.Benchmarks -- --quick-pvs 40
PVS_QUICK_DEBUG=1 dotnet run -c Release --no-build --project Content.Benchmarks -- --quick-pvs 8
```

Змінені/додані файли (не закомічено):

- `Content.Benchmarks/PvsQuickBench.cs` (новий)
- `Content.Benchmarks/Program.cs` (`--quick-pvs N`)
- `Content.Benchmarks/PvsBenchmark.cs` (шлях до мапи)
- `Content.Benchmarks/MapLoadBenchmark.cs` (тимчасовий фікс `ParamsSource`)


## Нативний shadow-режим PVS (Blood, 2026-12-24)

Після baseline реалізовано нативне ядро `tools/native/pvs-core` (Blood 0.0.22) і C# shadow-хід у
`RobustToolbox` за CVar `net.pvs_native` (0 = off, 1 = shadow; шлях до бібліотеки —
`net.pvs_native_lib` або env `PVS_CORE_LIB`).

Що перевіряється в shadow (без зміни штатного результату):
- Blood-планувальник `toSend` (`pvs_core_plan_pack`) проти реального `PvsSystem.GetEntityStates`;
- Blood-асемблер `GameState` wire-байтів (`pvs_core_assemble_pack`) проти `SerializeDirect`.

Локальні рантайм-прогони `PvsQuickBench` пройшли без розбіжностей:
- 2 гравці, `StaticTick`/`DirtyTick` (48 598 dirty transform-цілей);
- 8 гравців, DirtyTick (49 348 dirty transform-цілей);
- сценарій з відкритим BUI (`PVS_NATIVE_EXPAND=1`) для `ExpandPvsEvent`;
- паралельні PVS-сесії (`PVS_PARALLEL=4`).

Приклад запуску:

```sh
dotnet build Content.Benchmarks/Content.Benchmarks.csproj -c Release
PVS_NATIVE_DEBUG=1 PVS_NATIVE=1 \
  PVS_NATIVE_LIB="$PWD/tools/native/pvs-core/libpvs_core.dylib" \
  dotnet run -c Release --no-build --project Content.Benchmarks -- --quick-pvs 8
```

У логах з'являються `Native PVS planner shadow check passed` та
`Native PVS GameState wire shadow check passed`. Shadow-режим додає власні алокації/серіалізацію
(для діагностики), тому цифри швидкості з ним не порівнюються з baseline. Повний cutover
(`net.pvs_native = 2`) ще не реалізовано.


## Фазовий профіль і cutover-прототип (2026-12-24)

### Профіль 40 гравців (DirtyTick, baseline path)

`dotnet-trace collect --profile dotnet-sampled-thread-time` на `PvsQuickBench --quick-pvs 40`,
30–60 Dirty-ітерацій:

- `SerializeState` inclusive — ~24.33% усіх слотів потоку;
- `GetEntityStates` inclusive — ~22.93% (≈94% часу `SerializeState`);
- `GetEntityState` inclusive — ~21.54%, exclusive — ~19.02% (≈88% часу `SerializeState`);
- `AddPvsChunks` inclusive — ~2.57%; `AddEntity` inclusive — ~1.94%; сам Blood-план та
  wire-складання — одиниці відсотків.

Тобто основна вартість — саме побудова `EntityState`/контентних `ComponentGetState`, а не
перебір чанків чи складання `GameState`.

Перекриття між сесіями (`PVS_OVERLAP=1`): на 40 гравцях за тік ~101 444 `toSend`-входів,
~41 753 унікальних сутностей; при цьому унікальних `(entity, fromTick)` стільки ж, тобто повторне
використання стану — **×2.43** (на довших прогонах/іншому розкладі — до **×4.3**).

### Режим `net.pvs_native = 2` (експериментальний cutover)

Додано прототип:
- Blood `pvs_core_plan_states` повертає не лише `toSend`, а й дію на сутність
  (`action`: 0 = без стану, 1 = full, 2 = delta від `EntityLastAcked`, 3 = delta від `FromTick`)
  та `baseTick`;
- C# планує всі сесії одним батч-паком, будує `EntityState` один раз на ключ
  `(entity, action, baseTick)` для сутностей без `MetaDataFlags.SessionSpecific`, а потім
  повертає стани в пул по одному разу;
- результат `toSend` на тестових прогонах збігається з baseline за кількістю/унікальністю
  (`PVS_OVERLAP=1`), але повна байтова верифікація cutover ще не автоматизована.

Вимірювання показали, що **сам C#-пак для native-виклику поки що з'їдає виграш**:
- батч-пак ~1.5 МБ/тік, його складання ~16–24 мс, native-виклик ~3–7 мс, apply ~3–8 мс;
- разом із ~20 МБ алокацій на тік це дає `StaticTick` ~26–30 мс проти ~7 мс у baseline;
  `DirtyTick` шумно коливається (~110–240 мс проти ~84–133 мс), хоча фаза побудови станів
  уже коротшає завдяки спільному кешу.

### Висновок для наступного кроку

Нативне ядро коректне, але поточний «сирий» ABI-пак не можна використовувати як фінальний
шлях: треба прибрати щотікову серіалізацію/копіювання структури в C# (передавати нативці
прямі буфери/покажчики або кешувати незмінну частину входу між тіками), після чого повторити
заміри 40/80 гравців і додати байтову перевірку cutover проти baseline.

Додаткові env-перемикачі `PvsQuickBench`: `PVS_OVERLAP=1` (статистика перекриття),
`PVS_TRACE_DELAY_MS=...` (пауза для attach `dotnet-trace`), `PVS_ITERS=...` (кількість ітерацій).
Тимчасову діагностику `PVS_CUTOVER_DEBUG`/`PVS_WIRE_DUMP` прибрано після фіналізації.


## Фіналізація першої версії Blood cutover (2026-12-24)

Після прямої ABI-інтеграції прибрано основні накладні витрати cutover:

- колекція задач використовує кеш `PvsIndex → (EntityUid, MetaDataComponent)` із побудови паку,
  без словникових lookup-ів `NetEntity` на кожному вході;
- переюзні буфери плану/задач/результатів/паку між тіками;
- Blood віддає компактний план: спочатку індекси `toSend`, окремо лише записи з ненульовою дією
  стану; на статичному тіку це прибирає копіювання ~1.6 МБ плану на тік;
- C# читає план через `MemoryMarshal` спани без проміжних масивів.

### Фінальні цифри (40 гравців, `PVS_PARALLEL=8`, 20 ітерацій)

| Режим | StaticTick | Static alloc | DirtyTick | Dirty alloc | gen0 (dirty) |
|---|---:|---:|---:|---:|---:|
| baseline C# (`net.pvs_native=0`) | 7.29 мс | 1.16 МБ | 101.32 мс | 27.89 МБ | 4.80 |
| Blood cutover (`net.pvs_native=2`) | 7.35 мс | 1.21 МБ | 68.54 мс | 16.43 МБ | 2.75 |

- `StaticTick` практично зрівнявся з baseline (раніше було ~9–18 мс через пакування/копіювання).
- `DirtyTick` швидший ~1.48×, алокацій менше на ~11.5 МБ/тік, gen0 менше майже вдвічі.
- `toSend` на обох режимах ідентичний: `101444` / `41753`.

### Коректність і реальний клієнт

- Повторна байтова перевірка після оптимізації (8 гравців, 23 тіки × 8 сесій, 28 624 фрагменти
  `EntityState`): порядок сутностей і всі детерміновані фрагменти збігаються байт-в-байт;
  відмінності лише в сутностях із випадковими `NetUserId` dummy-сесій, які різняться й між двома
  запусками baseline.
- Локальний сервер і клієнт запущено з `--cvar net.pvs_native=2`; сервер завантажив
  `libpvs_core.dylib` (ABI 1), клієнт підключився і грав без помилок PVS.
- Під час ручного тесту помічено супутній клієнтський баг у вихідному клієнті: при `disconnect`
  із відкритим вікном спавну `PlacementManager.SwitchEditorContext` звертався до вже вимкненого
  `InputSystem`. Він не пов'язаний з PVS; щоб не змінювати `Robust.Client`/`Robust.Shared`
  (реальні клієнти працюють на підписаному оригінальному рушії), виправлення не залишаємо.
  CVar-и `net.pvs_native*` перенесено в `Robust.Server/GameStates/PvsNativeCVars.cs`.

### Що залишається поза межами першої версії

- `net.pvs_native = 2` лишається експериментальним CVar-ом (default 0).
- Варто додати v2 golden-фікстуру для `ExpandPvsEvent`/рекурсивних груп та перевірку кількох
  одночасних реальних клієнтів.


## Оновлення слабкого тестового сервера (2026-12-24)

Підготовлено окремий слабкий тестовий сервер (Ubuntu 22.04.5 x86_64,
2 ядра AMD EPYC 7543P, 1.9 GiB RAM, 4 GiB swap) до майбутнього smoke-тесту Blood:

- звільнено місце (дозволено користувачем): видалено старі непотрібні каталоги та build-output
  `bin`/`obj`; вільно на диску стало ~7.9G замість 514 MB; інші сервіси не чіпалися;
- контент оновлено з попередньої гілки до стану локалі на коміті `e2875d1` (03.12.2026);
- рушій `RobustToolbox` оновлено з `277.2.1` (`f47f6b02`) до `297.0.1` (`0f34dec2`);
- застосовано ті самі серверні зміни Blood, що й локально: 4 змінені файли
  `Robust.Server/GameStates/PvsSystem.*`/`PvsData.cs`, 3 нові файли `Pvs*.cs` (хеші файлів
  збігаються з локальними);
- скопійовано `Tools/native/pvs-core/` (включно з `libpvs_core.so`) і `docs/design/pvs-baseline.md`.

Linux x86_64 `libpvs_core.so` зібрано крос-компіляцією Blood `0.0.22` (glibc 2.34 max,
залежності лише `libc.so.6`/`ld-linux-x86-64.so.2`) і перевірено на цьому сервері через Python
`ctypes`: `pvs_core_abi_version() == 1`, `pvs_core_plan_pack` на golden-фікстурі повертає
`1212` байт. Сервер ще не збирали й не запускали; `config.toml` і старі скрипти запуску не
змінювалися.

### Збірка, запуск і A/B на 3 клієнтах (Box, 10 Hz)

- Сервер успішно зібрано на слабкому хості (`Content.Pirate.Server`, 0 errors).
- Запуск у `tmux` з `--cvar auth.mode=0 --cvar whitelist.enabled=false --cvar net.pvs_native=2
  --cvar net.pvs_native_lib=.../libpvs_core.so --cvar game.map=Box --cvar metrics.enabled=true`;
  `config.toml` лишився без змін (`map = "Dev"`, `auth.mode = 1`, `whitelist.enabled = true`,
  `tickrate = 10`).
- Підключено 3 клієнти (2 headless-привиди + реальний клієнт), сервер показував `players: 3`.
  У лозі підтверджено `Loaded native PVS library ... (ABI 1)`; PVS-помилок/mismatch немає.
  Два наявні `[ERRO]` не пов'язані з PVS: помилка даних мапи Box (`DeviceNetwork`, entity 27273)
  і відсутність `bin/Content.Client/Content.Pirate.Client.deps.json` для ACZ.
- 30-секундні вікна на одному запуску, перемикання `cvar net.pvs_native 0|2` без рестарту:

| Метрика | mode2 | mode0 (baseline) | mode2 (повтор) |
|---|---:|---:|---:|
| CPU сервера (одне ядро) | 21.9% | 22.1% | 23.5% |
| `Serialize States` | 1.078 ms/тік | **0.387 ms/тік** | 1.186 ms/тік |
| `Update Chunks & Overrides` | 0.085 ms/тік | 0.107 ms/тік | 0.085 ms/тік |
| `Get Chunks` | 0.019 ms/тік | 0.023 ms/тік | 0.021 ms/тік |
| `Clean Dirty` | 0.003 ms/тік | 0.003 ms/тік | 0.004 ms/тік |
| `Cull History` | 0.005 ms/тік | 0.006 ms/тік | 0.004 ms/тік |
| **Разом PVS** | 1.189 ms/тік | **0.527 ms/тік** | 1.304 ms/тік |
| gen0 GC / 30 с | +10 | +10 | +11 |
| gen1 GC / 30 с | 0 | +2 | +2 |

На цьому малому статичному сценарії mode2 повільніший за baseline у 2.3–2.5 раза по
`Serialize States` (і ~2.2–2.4 раза по всьому PVS). Це не суперечить 40-гравцевому бенчу:
там mode2 виграє на масовій побудові/дедуплікації dirty `EntityState`, а тут їх будується мало,
тому домінують фіксовані накладні витрати cutover-у.

### Профілювання `dotnet-trace` (mode2, 30 с)

На слабкому хості встановлено `dotnet-trace` 11 у `~/tools`, знято
`dotnet-sampled-thread-time` трасу `~/trace-mode2.nettrace` (51 MB) і сконвертовано в
`~/trace-mode2.speedscope.json` (3.8 MB). Агрегація inclusive по стеках:

| Функція | Час за 30 с | Частка `SerializeStatesNative` |
|---|---:|---:|
| `SerializeStatesNative` (усього) | 279.3 ms | 100% |
| └ `NativePlanStatesDirect` (Blood `plan_direct`) | 118.4 ms | 42% |
| └ `BuildNativeDirectPackBatch` | 98.0 ms | 35% |
| └ `Parallel.ForWorker` (3 окремі `Parallel.For`/тік) | 58.4 ms | 21% |
| └ `Buffer.ZeroMemoryInternal` | 4.5 ms | 2% |
| `GetEntityState` (побудова станів) | 2.3 ms | <1% |
| `SerializeDirect` (wire-серіалізація) | 5.6 ms | 2% |

Усередині `NativePlanStatesDirect` майже весь час — нативний код Blood (90.6 ms
`UNMANAGED_CODE_TIME` + 22.1 ms `?!?` + 5.6 ms `CPU_TIME`). Усередині
`BuildNativeDirectPackBatch` — 46.9 ms `CPU_TIME`, 30.4 ms `BinaryWriter.Write(uint)` і 16.1 ms
`CollectNativeGroups`. `Parallel.ForWorker` (58.4 ms) — це переважно оверхед трьох окремих
паралельних запусків на тік (Phase 1 — update/expand сесій, Phase 3 — побудова `EntityState`,
Phase 3b — роздача/серіалізація), а не сама робота.

### Висновки для оптимізації

1. **Тікрейт міняти не варто**: накладні витрати фіксовані на тік, тож 30 Hz лише втричі
   збільшить їх частоту. Профілювання на 10 Hz уже дало повну картину.
2. **Найбільший виграш — прибрати щотікову серіалізацію/парсинг chunk-таблиці**:
   - короткий крок: писати pack через `Span<byte>`/`BinaryPrimitives` і масове копіювання
     замість `BinaryWriter.Write(uint)` по полю (атакує ~30 ms/30с);
   - основний крок: кешувати chunk-таблицю (склад чанків, `map_idx`/`root_idx`/`lod0`) між
     тіками, передавати в Blood лише зміни/сесійні входи (список `(chunk_id, distance)`,
     `from_tick`, ліміти, expand/override події). На статичному Box це прибирає більшість
     запису pack та парсингу/алокацій у Blood.
3. **Прибрати три `Parallel.For` на тік**: Phase 1 (оновлення 3 сесій) робити послідовно або
   разом із Phase 3b; Phase 3b для малих `sessions.Length` — послідовно; паралелити лише
   справді важку побудову `EntityState` (або застосувати поріг). Це атакує ~58 ms/30с
   (~0.19 ms/тік).
4. **Оптимізувати/розпаралелити власне нативний планувальник**: зараз він обробляє сесії
   послідовно всередині Blood, тоді як baseline обробляє сесії паралельно на 2 ядрах; до того ж
   щотік алокує `Vec`-и на chunks/inputs/result/undo та парсить pack. Після кешування
   chunk-таблиці варто або прибрати ці алокації повторним використанням скретч-буферів, або
   дати C# змогу викликати планувальник по сесіях паралельно (якщо Blood-рантайм це дозволяє),
   або розпаралелити сесії всередині Blood.
5. Дрібне: прибрати алокації `new List<EntityUid>(...)` у `CaptureNativeExpand` щотік і
   перевірити, звідки `Buffer.ZeroMemoryInternal` (4.5 ms/30с) — ймовірно, великий буфер/списки.

Ціль: на 3-клієнтському Box `Serialize States` має бути не гірше за baseline (~0.39 ms/тік),
а на 40 гравцях зберегти поточний виграш на dirty-навантаженні.


## Оптимізація cutover після профілювання (2026-12-24)

За результатами профілю реалізовано три оптимізації без змін клієнта/shared/рушія поза
`Robust.Server`:

1. **Швидке пакування без `BinaryWriter`.** `PvsSystem.NativeCutover` пише сесійний pack у
   переюзний `byte[]` через `BinaryPrimitives` і масове копіювання індексів замість
   `MemoryStream`/`BinaryWriter.Write(uint)` по полю.
2. **ABI 2: chunk-таблиця більше не серіалізується в pack.** C# передає в
   `pvs_core_plan_direct` прямі C-сумісні масиви `RawChunkInfo` (24 байти) і плаский масив
   `u32` індексів сутностей; Blood читає їх через pointer без щотікового парсингу chunk-таблиці
   й алокації `Vec` на кожен чанк. Pack v2 (`PVSDIR2`) містить лише заголовок, force/global
   індекси та динамічні сесійні входи. `pvs_core_abi_version()` тепер повертає `2`.
   Додатково прибрано побайтове копіювання результату плану в Blood
   (`std.slice.copy_bytes`).
3. **Менше `Parallel.For` на малих сесіях.** Phase 1/3b виконуються послідовно, якщо сесій
   менше 4 (або `MaxDegreeOfParallelism <= 1`), а побудова станів — послідовно, якщо задач
   менше 32; для 40 гравців паралельність зберігається.

Локальна перевірка (`Content.Benchmarks --quick-pvs 3`, Box, `PVS_PARALLEL=2`,
`PVS_ITERS=100`, два послідовні прогони, повний `SendGameStates` з dummy-сесіями):

| Режим | StaticTick | DirtyTick |
|---|---:|---:|
| baseline C# (`net.pvs_native=0`) | 1.18–1.21 ms/tick | 20.3–20.5 ms/tick |
| Blood cutover (`net.pvs_native=2`) | **1.02 ms/tick** | **13.0–14.2 ms/tick** |

`toSendTotal=5262`, `uniqueEntities=4587` у обох режимах на 3 гравцях. Тобто локально
cutover тепер швидший за baseline навіть на малому статичному сценарії (~15%) і на dirty
(~35%). `blood test` — 4/4 pass; `--native-plan-test` на golden-фікстурі — `MATCH` (ABI 2).


## Профілювання production (31 гравець, 20 Hz) (2026-12-24)

Read-only перевірка production-сервера (6 vCPU, live ~31 гравець,
20 Hz, baseline C# PVS, `metrics.enabled=false`). Metrics тимчасово вмикалися через
локальний console socket лише для двох знімків із інтервалом 20 с, після чого вимкнені;
`metrics.host` повернено, listener закрито, `config.toml` не змінювався.

| Система / метрика | ms/tick | Частка |
|---|---:|---:|
| `EntitySystems` | 20.679 | 83.6% |
| `GameState` | 3.138 | 12.7% |
| PVS `Serialize States` | 1.982 | |
| PVS `Update Chunks & Overrides` | 0.917 | |
| PVS `Get Chunks` | 0.084 | |
| `PhysicsSystem` | 5.333 | |
| `PowerNetSystem` | 2.618 | |
| `NPCSystem` | 1.581 | |
| `AtmosphereSystem` | 1.107 | |
| `TemperatureSystem` | 0.704 | |

Тобто на production PVS — помітна, але не найбільша стаття витрат. Після стабілізації
PVS cutover наступними кандидатами для окремих Blood-ядер із власними прапорцями/fallback-ом
є PowerNet, Atmosphere/Temperature та NPC/Pathfinding; Physics — пізніше й окремо через
клієнтське передбачення та `Robust.Shared`.

## Прибирання глобального lock і паралельне direct-планування (2026-12-24)

Після concurrency-перевірки native-експортів прибрано консервативний `_nativeLock` з
викликів `pvs_core_plan_pack`, `pvs_core_assemble_pack` і `pvs_core_plan_direct`.
Lock лишився тільки для одноразового `EnsureNativeLoaded` (`_nativeInitLock`); shadow-
лічильники переведено на `Interlocked`.

Direct cutover тепер планує сесії паралельно, якщо `MaxDegreeOfParallelism > 1` і сесій
щонайменше 4:

- кожна сесія має власний переюзний `PackBuf`, `WorkerOutBuf` і стековий `ulong dataPtr`;
- спільні `PvsMetadata`, `RawChunkInfo` і масив `contents` читаються тільки на читання;
- `PvsData` кожної сесії лежить в окремій `DataMemory`, тому записи `LastSeen` не
  перетинаються;
- для малих сесій (<4) збережено один batch-виклик без `Parallel.For`;
- при `-2` (замалий out-буфер) Blood сам відкочує `LastSeen`, а C# повторює лише цю сесію
  з більшим буфером.

### Перевірка thread-safety і коректності

- Python stress: 8 потоків × 150 ітерацій `pvs_core_plan_direct` із спільними read-only
  metadata/chunks/contents і окремими `PvsData`/out/pack — 0 помилок, 0 розбіжностей,
  байт-ідентичний результат; окремо з `blood_thread_enter/leave`.
- ThreadSanitizer (`blood build --tsan`, C-харнес, 4/8 потоків, з enter і без): data races
  не знайдено.
- `pvs_core_plan_pack` і `pvs_core_assemble_pack`: 8 потоків × 100 викликів — однакові
  результати, 0 помилок.
- `-2` retry/rollback: перевірено для multi-session і per-session pack — `LastSeen`
  відновлюється до повтору, повтор дає повний план.
- Parity з baseline на 8 і 40 гравцях з `PVS_NATIVE_EXPAND=1` і
  `PVS_NATIVE_OVERRIDES=1` (global/force/session override/force-send): session hashes
  `toSend` збігаються, `Overlap` counts ідентичні.
- Shadow-режим (`net.pvs_native=1`, `PVS_PARALLEL=4`): planner і wire shadow checks
  пройшли без mismatch.

### Локальні результати (Release, Box, dummy-сесії)

40 гравців, `PVS_ITERS=20`, `PVS_PARALLEL=8` (baseline і Blood parallel) / `PVS_PARALLEL=1`
(Blood batch для порівняння):

| Режим | StaticTick | Static alloc | DirtyTick | Dirty alloc | gen0 (dirty) |
|---|---:|---:|---:|---:|---:|
| baseline C# (`native=0`, parallel=8) | 8.38 ms | 1.16 MB | 115.71 ms | 27.74 MB | 4.75 |
| Blood batch (`native=2`, parallel=1) | 10.99 ms | 1.11 MB | 113.40 ms | 16.33 MB | 2.70 |
| Blood parallel direct (`native=2`, parallel=8) | **4.96 ms** | 1.20 MB | **69.52 ms** | 16.56 MB | 2.90 |

`toSendTotal=101444` / `uniqueEntities=41753` однакові в усіх трьох режимах.
Паралельне direct-планування дало ~2.2× швидший статичний тік проти batch-планувальника в
тому ж прогоні й ~1.7× швидший dirty-тік проти baseline.

3 гравці, `PVS_PARALLEL=2`, `PVS_ITERS=100`: baseline C# 1.37 ms static / 18.07 ms dirty;
Blood cutover 1.07 ms static / 13.56 ms dirty; `toSendTotal=12373`, `uniqueEntities=9624`
однакові для обох режимів.

8 гравців без спеціальних сценаріїв, `PVS_PARALLEL=8`, `PVS_ITERS=20`: baseline 1.86 ms
static / 19.55 ms dirty; Blood parallel 2.10 ms static / 18.28 ms dirty; counts однакові
(`20104` / `15599`). На 40 гравцях із expand/overrides паралельний Blood був швидшим за
baseline: 5.11 vs 6.84 ms static і 38.98 vs 56.47 ms dirty (10 ітерацій).


## Стабілізація draft-гілки (2026-12-24)

- Server-гілку `feat/blood-native-server` перебазовано на актуальний `origin/master` (`b0d951f`),
  а engine-гілку `feat/blood-native-pvs` — на `v297.0.4` (`346f22c`); engine PR тепер має
  власну базову гілку `goob-297.0.4` замість старого `master` форку, тому diff містить лише
  один engine-коміт. Зайву зміну `MapLoadBenchmark.cs` прибрано.
- Додано фокусний тест `Tools/native/pvs-core/tests/direct_stress.py`: перевіряє batch vs
  per-session parity, force/global/expand/session-override, бюджети й visibility masks,
  `-2` rollback/retry для batch і single-session, а також паралельні виклики `plan_direct`
  із спільними read-only metadata/chunks/contents (можна з `blood_thread_enter/leave`).
- Перевірено fallback на C#: відсутня бібліотека й stub з ABI 1 дають зрозумілу помилку в
  лозі й сервер працює далі на baseline; `quick-pvs` завершується успішно.
- Linux `libpvs_core.so` — ELF x86-64, експортує `pvs_core_abi_version`, `plan_direct`,
  `plan_pack`, `assemble_pack`; локальна Release-збірка після ребазу проходить з 0 errors.
- Після ребазу parity збережено на новому контенті: 3 гравці — `toSendTotal=8262`,
  `uniqueEntities=6279`; 40 гравців — `61440` / `33232` в обох режимах. На 40 гравцях
  (`PVS_PARALLEL=8`, 10 ітерацій) baseline 7.83 / 61.71 ms static/dirty, Blood cutover
  4.80 / 43.66 ms.


## Виправлення review v0idRift (2026-12-25)

Оновлено Blood `0.0.22 → 0.0.23`; `libpvs_core.dylib` і крос-компільований Linux
`libpvs_core.so` перезібрано. ABI лишився `2`; `.so` експортує всі 5 функцій, залежності
лише `libc.so.6`/`ld-linux-x86-64.so.2`, max glibc `GLIBC_2.34`. Production не змінювався й
не перезапускався.

### P1 — UI `EntityState` не шариться між сесіями

`UserInterfaceComponent` генерує recipient-залежний `Actors`-стан, але не має
`MetaDataFlags.SessionSpecific`. Додано `PvsSystem.CanShareNativeEntityState(uid, meta)`:
спільний кеш `EntityState` у native cutover (і в діагностичному C#-контролі) відхиляє
`UserInterfaceComponent`. `PvsFixtureDumper`/`PvsPlannerFixtureDumper` ставлять player UID
першими й додають UI-ціль із різним `Actors` для двох сесій; фікстури регенеровано
(`session-*.bin` 57 900 байт, `planner-0.pack` 442 852 байти, SHA-256
`529a5617…b524b`). `planner_tests.blood` відхиляє `.None`, `wire_tests.blood` перевіряє
обидві сесії й відмінність `session-0.bin`/`session-1.bin`. Інтеграційний
`TestUiStateNotSharedAcrossSessionOrdersCutover` проходить для обох порядків сесій і для
full (`UserInterfaceComponentState`) та delta (`UserInterfaceActorsDeltaState`) станів.

### P1 — часткова відмова, rollback, retry

- `direct.blood` більше не пише `PvsData`/`LastSeen` і не веде undo; `DirectRun`
  використовує `std.Set<u32> seen`. `pvs_core_plan_direct` read-only, при `-2` дані не
  змінюються.
- C# `SerializeStatesNative` спочатку планує всі сесії; `PvsData.LastSeen` комітиться в
  Phase 2 лише після успіху всіх сесій. На помилці `AbortNativeCutoverSessions` чистить
  `ToSend`/`States`/`Chunks`/shadow-поля, `ClearNativeReferences` — кеші, задачі, результати
  й chunk-мапи; `SerializeStatesNative` повертає `false`, і `SerializeStates` у той самий
  тік виконує C# baseline. `_replay.Update()` викликається лише після успішного планування,
  історія видалень не втрачається.
- Out-буфер росте динамічно (`GrowNativeOutputBytes`) аж до `NativeMaxOutputBytes` замість
  3 фіксованих спроб 16/32/64 KiB; перевірено stub-тестом із вимогою >64 KiB.

### P2 — retention, shadow snapshot, loader retry

- `NativeSessionPack` більше не тримає `PvsSession`.
- Shadow-снапшот `PvsSession.NativeDataSnapshot` — `Dictionary<int, PvsData>` лише зі
  зміненими pre-tick записами; `NativeShadowActive` записує їх в обох `AddEntity`-шляхах;
  після перевірки словник і `NativeExpectedPlan` чистяться.
- Shadow-сесії ротуються за `net.pvs_native_shadow_sessions` (default `4`, `0` = усі),
  `NativeShadowIndex` виставляється в `UpdateSessions`.
- `EnsureNativeLoaded` скидає retry-gate при зміні `net.pvs_native`/`net.pvs_native_lib`;
  додано серверний тестовий хук `ResetNativeForTests`.

### P3 — глибокий обхід expand-груп

`direct_apply_children` і `apply_children` замінено лінійним DFS pre-order замість
квадратичних рекурсивних сканів; семантика бюджетного обрізання на вкладеній глибині
збережена. `direct_stress.py` перевіряє вкладений budget-cut (`enter_limit=7`:
`[[3,4,5,100,101,102,103,104]]` для 4-сесійного batch).

### Перевірки

- `blood check` ok; `blood test`: 4/4 pass (2 виконані, 2 з кешу).
- `direct_stress.py` (4 потоки, 5 і 10 ітерацій, з/без `--enter`): batch/per-session parity,
  `-2` retry + deferred commit, вкладений budget-cut, concurrency — OK.
- `--native-plan-test` на `planner-0.pack`: ABI 2, `plan_pack=1212`, 2 сесії × 150,
  `MATCH`.
- `PvsNativeTest`: 6/6 pass з `PVS_CORE_LIB=…/libpvs_core.dylib` (UI state, partial fallback,
  buffer >64 KiB, loader retry, UI cutover order/full/delta, direct shadow leave/re-entry).
- `PvsQuickBench`: mode2 з відсутньою бібліотекою падає з explicit `InvalidOperationException`
  (`0/3 ticks used native cutover`); mode1 з відсутньою бібліотекою теж падає
  (`no native shadow checks ran`), щоб не видавати C# baseline за shadow-прогін.
- Mode1: 8 гравців — static/dirty по 80 shadow + 80 direct + 160 wire, 0 mismatch;
  40 гравців — по 80 shadow + 80 direct + 800 wire, 0 mismatch (4 shadow-сесії ротуються).

### Локальні цифри (2026-12-25, Blood 0.0.23, Release, `PvsQuickBench`)

40 гравців, `PVS_PARALLEL=8`, `PVS_ITERS=20`:

| Режим | StaticTick | Static alloc | DirtyTick | Dirty alloc | gen0 (dirty) |
|---|---:|---:|---:|---:|---:|
| baseline C# (`native=0`) | 7.346 ms | 1.15 MB | 86.810 ms | 26.93 MB | 4.65 |
| C# shared cache (`native=0`, `PVS_CSHARP_SHARED=1`) | 8.740 ms | 2.02 MB | 95.822 ms | 28.07 MB | 4.45 |
| Blood cutover (`native=2`, 20/20 тіків) | **5.239 ms** | 1.25 MB | **74.021 ms** | **19.56 MB** | **3.40** |

3 гравці, `PVS_PARALLEL=2`, `PVS_ITERS=100`: baseline 1.279 / 21.011 ms (static/dirty),
shared control 1.570 / 36.066 ms, Blood cutover 1.355 / 16.618 ms (100/100 тіків).
Static на малому сценарії в межах шуму (у цьому прогоні +6%); dirty — ~21% швидше.
`toSend`/`uniqueEntities` однакові між режимами.

### Статус

`net.pvs_native = 2` лишається експериментальним draft-режимом (default `0`); після
виправлень P1/P2/P3 потрібен повторний review і окремий дозвіл на будь-яке production
ввімкнення.


## ABI 3: спільні wire-фрагменти, бітсет і фіналізація PVS (2026-12-25)

### Що додано (тільки `Robust.Server/GameStates/` і `Tools/native/pvs-core/`)

- **ABI 3 і `pvs_core_assemble_direct` (`net.pvs_native_wire`, default `true`):**
  - `wire.blood` / `export.blood`: `RawFragSlice`, `varint32_len`, `write_varint32_slice` і
    zero-alloc `assemble_direct_into` (Pass 1: валідація + точний розмір; Pass 2: копіювання
    через `std.slice.copy_bytes` + libc `memcpy` через `extern service RawMem`; `"memcpy"`
    додано до `package.blood` `ffi.symbols` без нових бібліотечних залежностей).
  - C# (`PvsSystem.NativeCutover.cs`): кожен унікальний `EntityState` серіалізується один раз
    у пулений `MemoryStream` воркера; `_deletedEntities` кодуються один раз на тік; `PlayerStates`
    кодуються на сесію; `pvs_core_assemble_direct` збирає `GameState` (`force_reliable = 0`,
    як у `new GameState(...)`). На помилці сесія падає назад на `SerializeDirect`.
  - Після першого заміру виявлено дві регресії в `wire=1` (`70.582 ms / 21.30 MB` проти
    `70.277 ms / 19.88 MB` для `wire=0` на 40p DirtyTick): `RobustSerializer.Serialize` брав
    `lock (_statsLock)` ~41 753 рази/тік, а `GetMemoryStream((int)written)` виділяв
    `LargeBuffer` замість пулених 128 KiB блоків. Обидві усунуто: прямий lock-free
    `NetSerializer.Serializer` (кешується через обхід `BaseType` до `RobustSerializer._serializer`
    з безпечним fallback) і 0-arg `RobustMemoryManager.GetMemoryStream()`.
- **Бітсет і одноразове читання `RawMeta` у `direct.blood`:** `std.Set<u32> seen` замінено
  на плоский `Vec<u64> seen_bits`; у циклах `global_overrides` і вмісту чанків `seen_bits`
  перевіряється до читання `RawMeta`/`RawPvsData`, а `RawMeta` читається один раз.
- **Обмеження wire-shadow:** `NativeGameStateShadowCheck` у `PvsSystem.Session.cs` тепер
  виконується лише під `ShouldCheckNativeShadow(session)` (раніше на 40p виконувалось 800
  wire-перевірок замість 80).
- **Дрібні C#-виправлення:** `_uiQuery.HasComponent` замість `HasComp<UserInterfaceComponent>`,
  очищення лише торкнутих слотів `_nativeIndexMetas` через `_nativeCachedIndices` (без
  `Array.Clear` по `_nativeIndexUids` і всьому масиву), перевірка `_nativeTaskKeys.TryGetValue`
  до `CanShareNativeEntityState`.
- **Бенчмарк і тести:** `PvsQuickBench` підтримує `PVS_BENCH_SERIALIZE=1` і
  `PVS_NATIVE_WIRE=0|1` з валідацією `_nativeWireAssembledSessions`/`_nativeWireFallbacks`.
  Додано 3 тести у `PvsNativeTest`: побайтова відповідність `pvs_core_assemble_direct` до
  `SerializeDirect` (з UI, видаленнями, `PlayerStates` і `DeserializeDirect`), fallback при
  помилці `assemble_direct` і ліміт `net.pvs_native_shadow_sessions` для wire.

### Перевірки ABI 3

- `blood check` ok; `blood test`: 5/5 pass (4 executed, 1 cached); `libpvs_core.dylib` і
  `pvs_core.h` перезібрано під ABI 3.
- `direct_stress.py`: 8×30 (`enter=False`) і 4×10 (`enter=True`) — parity, `-2` retry,
  nested budget-cut, `pvs_core_assemble_direct` layout/validation/concurrency — OK.
- `--native-plan-test` на `planner-0.pack`: `ABI version: 3`, `1212`, `MATCH`.
- `PvsNativeTest`: **9/9 pass** (55 s, 0 failed, 0 skipped).
- Shadow mode (`PVS_NATIVE=1`, 40p, `PVS_PARALLEL=8`, `PVS_ITERS=20`, `shadow_sessions=4`):
  static `80 / 80 / 80`, dirty `80 / 80 / 80`, **0 mismatch** (`22.632 / 138.474 ms`).

### Локальні цифри (2026-12-25, Blood 0.0.23, ABI 3, Release, `PvsQuickBench`)

40 гравців (`PVS_PARALLEL=8`, `PVS_ITERS=20`, 56 536 dirty targets):

| Режим | StaticTick | Static alloc | DirtyTick | Dirty alloc | gen0 (dirty) |
|---|---:|---:|---:|---:|---:|
| baseline C# (`native=0`, dummy) | 7.045 ms | 1.15 MB | 73.743 ms | 26.59 MB | 4.65 |
| Blood ABI 3 (`native=2`, dummy, run 1) | 6.496 ms | 1.26 MB | 74.820 ms | 19.56 MB | 3.35 |
| Blood ABI 3 (`native=2`, dummy, run 2) | **5.842 ms** | 1.27 MB | **68.031 ms** | **19.56 MB** | **3.35** |
| baseline C# (`native=0`, `serialize=1`) | 13.270 ms | 1.47 MB | 111.829 ms | 27.75 MB | 4.75 |
| Blood ABI 3 (`native=2`, `serialize=1`, `wire=0`) | **8.415 ms** | 1.58 MB | 123.006 ms | **19.88 MB** | **3.35** |
| Blood ABI 3 (`native=2`, `serialize=1`, `wire=1`, 800/800) | 9.685 ms | 1.58 MB | **104.439 ms** | 21.26 MB | 3.60 |

3 гравці (`PVS_PARALLEL=2`, `PVS_ITERS=100`, 51 874 dirty targets):

| Режим | StaticTick | Static alloc | DirtyTick | Dirty alloc | gen0 (dirty) |
|---|---:|---:|---:|---:|---:|
| baseline C# (`native=0`, dummy) | 1.919 ms | 0.07 MB | 20.727 ms | 4.52 MB | 0.77 |
| Blood ABI 3 (`native=2`, dummy) | **1.076 ms** | 0.07 MB | **14.266 ms** | **3.98 MB** | **0.67** |
| baseline C# (`native=0`, `serialize=1`) | 2.640 ms | 0.10 MB | 21.585 ms | 4.55 MB | 0.77 |
| Blood ABI 3 (`native=2`, `serialize=1`, `wire=0`) | 3.003 ms | 0.10 MB | 22.157 ms | **3.98 MB** | **0.67** |
| Blood ABI 3 (`native=2`, `serialize=1`, `wire=1`, 300/300) | **2.446 ms** | 0.11 MB | **16.432 ms** | 4.00 MB | **0.67** |

На реальній серіалізації (`PVS_BENCH_SERIALIZE=1`) `wire=1` швидший за `wire=0` на
**18.6 ms (−15.1%)** на 40p DirtyTick і на **5.7 ms (−25.8%)** на 3p DirtyTick, а проти
C# baseline дає **−6.6% / −23.4% alloc** на 40p Dirty, **−27% / −7.3%** на 40p/3p Static і
**−23.9% / −12.1% alloc** на 3p Dirty.

### Чесне застереження щодо `net.pvs_csharp_shared_cache` і Linux `.so`

- `net.pvs_csharp_shared_cache` що-тіка алокує два нові `ConcurrentDictionary` під
  конкуренцією потоків, допускає повторну побудову при гонці та завершує тік однопоточним
  очищенням; тому він **не є чесним контролем** для двофазної дедуплікації (у попередньому
  прогоні дав `8.740 / 95.822 ms` проти baseline `7.346 / 86.810 ms`). **`StaticTick`**
  ізолює швидкість нативного планування, тоді як **`DirtyTick` + `PVS_BENCH_SERIALIZE=1`**
  відображає комбінований ефект двофазної дедуплікації `EntityState` і спільного складання
  wire-фрагментів.
- Wall-time помітно варіюється між серіями запусків (до того як увімкнули `_nativeRawSerializer`,
  40p `serialize=1` у попередньому вікні давав `87.57 / 70.28 / 70.58 ms` через інше фонове
  навантаження/термальний режим), тому порівнюйте цифри всередині однієї серії.
- **`Tools/native/pvs-core/libpvs_core.so` досі зібраний під ABI 2** (на цьому macOS-хості
  немає Ubuntu 22.04 sysroot для крос-компіляції). Перед тестуванням ABI 3 на Linux `.so`
  потрібно перезібрати з sysroot; зі старим ABI 2 `EnsureNativeLoaded` залогує невідповідність
  версії й безпечно працюватиме на C# baseline.
