# pvs_core (Blood)

Нативне ядро доставки стану для PVS (див. `docs/design/pvs-baseline.md`).

## Поточний стан (ABI 3, фіналізація PVS, 2026-12-25)

`pvs_core` реалізує експериментальний cutover-шлях (`net.pvs_native = 2`), складання
`GameState` wire-байтів зі спільних пресеріалізованих фрагментів (`net.pvs_native_wire = true`)
і shadow-режим (`net.pvs_native = 1`). `net.pvs_native = 0` лишається baseline за замовчуванням;
Blood збирається компілятором `0.0.23`.

- `planner.blood` — планування PVS `toSend` і дій на сутність (full/delta, `baseTick`);
- `direct.blood` — прямий pointer-based планувальник: читає `PvsMetadata`/`PvsData` з
  некерованої пам'яті C# без щотікової серіалізації метаданих і повертає компактний план.
  Планування **read-only**: жодних записів у `PvsData`/`LastSeen` і без undo-логіки;
  дедуплікація замінена плоским бітсетом `seen_bits: Vec<u64>` замість `std.Set<u32>`, у циклах
  `global_overrides` і вмісту чанків `RawMeta` читається лише раз після перевірки бітсета.
  Рекурсивні expand-групи обходяться лінійним DFS pre-order зі збереженням семантики
  бюджетних обрізань на будь-якій глибині;
- `wire.blood` — збирання `GameState` wire-байтів (`assemble_from_pack` для shadow та
  zero-alloc `assemble_direct_into` для cutover через `std.slice.copy_bytes` + libc `memcpy`
  через `extern service RawMem`, без додаткових бібліотечних залежностей);
- `export.blood` — C ABI (`ABI_VERSION = 3`) для C# інтеграції в `RobustToolbox`;
- C# cutover планує всі сесії (паралельно за потреби) і **лише після успішного планування
  всіх сесій** комітить `PvsData.LastSeen` та історію `PreviouslySent`; на будь-якій помилці
  планування прибирає незавершені посилання й у той самий тік падає назад на C# baseline
  без втрати історії видалень. Out-буфер росте динамічно аж до `NativeMaxOutputBytes`;
- спільна wire-серіалізація (`net.pvs_native_wire = true`, default): кожен унікальний
  `EntityState` серіалізується **один раз** у пулений `MemoryStream` воркера через прямий
  lock-free `NetSerializer.Serializer` (без 41 тис. захоплень `RobustSerializer._statsLock`/тік),
  після чого `pvs_core_assemble_direct` збирає `GameState` кожної сесії напряму в
  `WireOutBuf` із перенесенням у пулений 0-arg `RobustMemoryManager.GetMemoryStream()`;
  на помилці сесія прозоро падає назад на C# `SerializeDirect`;
- дрібні C#-оптимізації cutover: кешований `_uiQuery`, очищення лише торкнутих слотів
  `_nativeIndexMetas` через `_nativeCachedIndices` (без `Array.Clear` по `_nativeIndexUids`
  і всьому масиву), перевірка `_nativeTaskKeys.TryGetValue` до `CanShareNativeEntityState`;
- спільний C# кеш `EntityState` у cutover не переюзає стани сутностей із
  `UserInterfaceComponent` (вона recipient-залежна, хоч і без `SessionSpecific`), тому порядок
  сесій не впливає на вміст стану;
- `net.pvs_native = 1`: shadow-перевіряються `plan_pack` (toSend), прямий `plan_direct`
  (toSend + action/baseTick + read-only) і `assemble_pack` (wire-байти) проти реального
  результату C#; кількість shadow-сесій на тік (включно з `NativeGameStateShadowCheck`)
  обмежується `net.pvs_native_shadow_sessions` (default 4, ротація по сесіях, `0` = усі).

> **Увага щодо Linux:** `Tools/native/pvs-core/libpvs_core.so` у репозиторії досі зібраний під
> **ABI 2** (на цьому macOS-хості немає Ubuntu 22.04 sysroot для крос-компіляції). Перед
> використанням ABI 3 на Linux `.so` треба перезібрати з sysroot; при підключенні старого ABI 2
> сервер залогує помилку версії й безпечно залишиться на C# baseline.

## C ABI

```c
uint32_t pvs_core_abi_version(void); // == 3
int64_t pvs_core_plan_pack(const uint8_t *pack, size_t pack_len, uint8_t *out, size_t out_len);
int64_t pvs_core_assemble_pack(const uint8_t *pack, size_t pack_len, uint8_t *out, size_t out_len);
int64_t pvs_core_assemble_direct(
    uint32_t from_tick, uint32_t to_tick, uint32_t last_input, uint8_t force_reliable,
    const uint8_t *deletions_ptr, size_t deletions_len,
    uint64_t frags_ptr, uint32_t frags_len,
    uint64_t task_ids_ptr, uint32_t task_id_count,
    const uint8_t *player_states_ptr, size_t player_states_len,
    uint8_t *out_ptr, size_t out_len);
int64_t pvs_core_plan_states(const uint8_t *pack, size_t pack_len, uint8_t *out, size_t out_len);
int64_t pvs_core_plan_direct(
    uint64_t meta_ptr, uint32_t meta_len, uint64_t data_ptrs_ptr,
    uint64_t chunks_ptr, uint32_t chunk_count,
    uint64_t contents_ptr, uint32_t contents_len,
    const uint8_t *pack, size_t pack_len, uint8_t *out, size_t out_len);
```

`chunks_ptr` вказує на C-сумісний масив `RawChunkInfo` (24 байти: `u32 map_idx`, `u32 root_idx`,
`u8 same_root_map`, 3 байти паддингу, `u32 lod0`, `u32 contents_start`, `u32 contents_count`),
`contents_ptr` — на плаский масив `u32` індексів сутностей. Отже, chunk-таблиця більше не
серіалізується в pack і не парситься/не алокується в Blood щотік: `pack` v2 (`PVSDIR2`)
містить лише динамічні сесійні входи (ліміти, expand/override, список `(chunk_id, distance)`).

Усі `plan_*`/`assemble_*` повертають кількість записаних байт, `-1` на помилку парсингу і `-2`,
якщо `out` замалий. `pvs_core_plan_direct` read-only, тому при `-2` `PvsData` не змінюється;
C# просто повторює виклик із більшим буфером. `LastSeen` комітиться в C# лише після успішного
планування всіх сесій.

`pvs_core_plan_direct` повертає компактний план:

```
u32 session_count
для кожної сесії:
  u32 toSend_count
  [u32 index] * toSend_count
  u32 state_count
  [u32 index, u32 action, u32 base_tick] * state_count
```

`action`: `1` = full state, `2` = delta від `EntityLastAcked`, `3` = delta від `FromTick`.
Записи з `action = 0` (лише `toSend`, без стану) у `state_count` не потрапляють.
Планувальник зберігає для них лише індекс. Перед записом у буфер виклику він перевіряє
розмір усіх сесій разом. Якщо повертається `-2`, вихідний буфер лишається незмінним.

## Швидкість (локально, 2026-12-25, Blood 0.0.23, ABI 3)

Повний `SendGameStates` (`PvsQuickBench`, Release, macOS M1 Pro). Додано
`PVS_BENCH_SERIALIZE=1` для заміру реальної `NetSerializer`-серіалізації на dummy-сесіях і
`PVS_NATIVE_WIRE=0|1` для порівняння C# `SerializeDirect` проти спільних фрагментів через
`pvs_core_assemble_direct`.

40 гравців (`PVS_PARALLEL=8`, `PVS_ITERS=20`, 56 536 dirty targets):

| Режим | StaticTick | Static alloc | DirtyTick | Dirty alloc | gen0 (dirty) |
|---|---:|---:|---:|---:|---:|
| baseline C# (`native=0`, dummy) | 7.045 мс | 1.15 МБ | 73.743 мс | 26.59 МБ | 4.65 |
| Blood cutover ABI 3 (`native=2`, dummy, run 1) | 6.496 мс | 1.26 МБ | 74.820 мс | 19.56 МБ | 3.35 |
| Blood cutover ABI 3 (`native=2`, dummy, run 2) | **5.842 мс** | 1.27 МБ | **68.031 мс** | **19.56 МБ** | **3.35** |
| baseline C# (`native=0`, `serialize=1`) | 13.270 мс | 1.47 МБ | 111.829 мс | 27.75 МБ | 4.75 |
| Blood cutover (`native=2`, `serialize=1`, `wire=0`) | **8.415 мс** | 1.58 МБ | 123.006 мс | **19.88 МБ** | **3.35** |
| Blood cutover (`native=2`, `serialize=1`, `wire=1`, 800/800) | 9.685 мс | 1.58 МБ | **104.439 мс** | 21.26 МБ | 3.60 |

3 гравці (`PVS_PARALLEL=2`, `PVS_ITERS=100`, 51 874 dirty targets):

| Режим | StaticTick | Static alloc | DirtyTick | Dirty alloc | gen0 (dirty) |
|---|---:|---:|---:|---:|---:|
| baseline C# (`native=0`, dummy) | 1.919 мс | 0.07 МБ | 20.727 мс | 4.52 МБ | 0.77 |
| Blood cutover ABI 3 (`native=2`, dummy) | **1.076 мс** | 0.07 МБ | **14.266 мс** | **3.98 МБ** | **0.67** |
| baseline C# (`native=0`, `serialize=1`) | 2.640 мс | 0.10 МБ | 21.585 мс | 4.55 МБ | 0.77 |
| Blood cutover (`native=2`, `serialize=1`, `wire=0`) | 3.003 мс | 0.10 МБ | 22.157 мс | **3.98 МБ** | **0.67** |
| Blood cutover (`native=2`, `serialize=1`, `wire=1`, 300/300) | **2.446 мс** | 0.11 МБ | **16.432 мс** | 4.00 МБ | **0.67** |

> **Застереження щодо `net.pvs_csharp_shared_cache` і вимірів:** діагностичний C#-контроль
> створює два нові `ConcurrentDictionary` щотік під конкуренцією потоків, допускає дубльовану
> побудову при гонці та робить однопоточний скан очищення, тому він **не є рівноцінним**
> контролем для двофазної дедуплікації (попередній замір 40p: `8.740 / 95.822 мс` проти
> baseline `7.346 / 86.810 мс`). Чесніше читати цифри так: **`StaticTick`** ізолює швидкість
> нативного планування, а **`DirtyTick` + `PVS_BENCH_SERIALIZE=1`** — сумарний ефект
> двофазної дедуплікації `EntityState` і спільного складання wire-фрагментів. Числа залежать
> від GC, паралелізму та фонового навантаження.

## Виправлення review v0idRift (2026-12-25)

- **P1: UI EntityState не шариться між сесіями.** `CanShareNativeEntityState` відхиляє
  `UserInterfaceComponent`; фікстури (`PvsFixtureDumper`, `PvsPlannerFixtureDumper`) містять
  UI-ціль із recipient-залежним станом; `planner_tests.blood` не приймає `.None`, а
  `wire_tests.blood` перевіряє обидві сесії та відмінність bin-файлів.
- **P1: часткова відмова/rollback/retry.** Blood не пише `PvsData`; C# комітить `LastSeen`
  після всіх сесій, прибирає посилання при abort, повертає C# baseline у тому ж тіку;
  тести `TestPartialNativePlanningFailureFallsBackAndKeepsDeletionHistory`,
  `TestNativeOutputBufferGrowsPast64KiB`, `TestNativeLoaderRetriesAfterConfigChange`.
- **P3: глибока рекурсія expand-груп.** `direct_apply_children`/`apply_children` замінено
  лінійним DFS pre-order; `direct_stress.py` перевіряє вкладені budget-cut сценарії.
- **P2: retention/shadow cvar.** `NativeSessionPack` більше не тримає `PvsSession`;
  `ClearNativeReferences` чистить кеші/задачі/результати; `Abort` чистить сесії.
  Shadow-снапшот зберігає лише змінені pre-tick `PvsData`, сесії ротуються
  `net.pvs_native_shadow_sessions`; `direct_stress` перевіряє явний commit і read-only.
- **Діагностика/бенчмарк.** `net.pvs_csharp_shared_cache` — C#-контроль із тим самим
  спільним кешем; `PvsQuickBench` читає реальні лічильники backend, перевіряє, що mode2
  справді використав native cutover на кожному тіку, а mode1 реально виконав shadow-перевірки
  без mismatch.

## Коректність

- `toSend` у mode2 збігається з baseline поелементно; на golden-фікстурах і бенчмарках
  `toSend`/`uniqueEntities` збігаються.
- Shadow mode1: `plan_pack`, `plan_direct` (індекси, дія, `baseTick`, read-only) і
  `assemble_pack` збігаються з C# і всі три тепер обмежені `net.pvs_native_shadow_sessions`
  (default 4): 40 гравців (`PVS_ITERS=20`) — 80 shadow + 80 direct + 80 wire на static і на
  dirty, 0 mismatch.
- `blood check` ok; `blood test` 5/5 pass (включно з `assemble_direct` на обох фікстурах,
  `-2` при `len - 1`, `-1` на невалідному `task_id`/порожніх списках).
- `direct_stress.py` (ABI 3, 8×30 без `--enter` і 4×10 з `--enter`): parity, `-2` retry,
  nested budget-cut, `pvs_core_assemble_direct` layout/validation/concurrency — OK.
- `--native-plan-test` на `planner-0.pack`: `ABI version: 3`, `1212`, `MATCH`.
- `PvsNativeTest` (9 інтеграційних тестів, повний локальний прогін 9/9):
  UI state не шариться; часткова відмова планувальника з fallback і збереженням історії
  видалень; ріст out-буфера понад 64 KiB; retry завантаження бібліотеки після зміни cvar;
  UI cutover у двох порядках сесій для full і delta станів; direct shadow parity через
  leave/re-entry сутності; побайтова тотожність `pvs_core_assemble_direct` із `SerializeDirect`
  (включно з `EntityDeletions`, `PlayerStates`, UI-різницею і `DeserializeDirect`);
  fallback на C# при помилці `assemble_direct`; ліміт `net.pvs_native_shadow_sessions` для wire.
- Реальний локальний сервер+клієнт у режимі `net.pvs_native = 2` перевірено раніше: гра
  запускається, взаємодія працює. Після останніх review-виправлень production не чіпався.

## Команди

```sh
cd Tools/native/pvs-core

export PATH="$HOME/.blood/bin:$PATH"
export BLOOD_CC=/opt/homebrew/opt/llvm@20/bin/clang # macOS; на Linux не потрібно

blood check
blood test

# Збірка нативної бібліотеки + C-заголовка
blood build pvs_core --emit cdylib --emit-header pvs_core.h -o libpvs_core.dylib

# C# P/Invoke перевірка на planner-фікстурі
cd ../..
dotnet run -c Release --no-build --project Content.Benchmarks -- \
  --native-plan-test Tools/native/pvs-core/fixtures/box-2p/planner-0.pack \
  Tools/native/pvs-core/libpvs_core.dylib

# Фокусні тести direct ABI 2: batch/per-session parity, expand/override/force,
# бюджет/видимість, вкладені budget-cut, -2 retry, read-only/deferred commit і паралельні виклики.
python3 Tools/native/pvs-core/tests/direct_stress.py \
  Tools/native/pvs-core/libpvs_core.dylib --threads 8 --iters 30
python3 Tools/native/pvs-core/tests/direct_stress.py \
  Tools/native/pvs-core/libpvs_core.dylib --threads 4 --iters 10 --enter

# C# інтеграційні тести (пропускаються, якщо lib не знайдено)
PVS_CORE_LIB="$PWD/Tools/native/pvs-core/libpvs_core.dylib" \
  dotnet test Content.IntegrationTests/Content.IntegrationTests.csproj -c Release \
  --no-build --filter "FullyQualifiedName~PvsNativeTest"

# Швидкий бенчмарк (matrix)
PVS_PARALLEL=8 PVS_ITERS=20 dotnet run -c Release --no-build --project Content.Benchmarks -- --quick-pvs 40
PVS_NATIVE=2 PVS_CORE_LIB="$PWD/Tools/native/pvs-core/libpvs_core.dylib" \
  PVS_PARALLEL=8 PVS_ITERS=20 dotnet run -c Release --no-build --project Content.Benchmarks -- --quick-pvs 40
PVS_NATIVE=1 PVS_CORE_LIB="$PWD/Tools/native/pvs-core/libpvs_core.dylib" \
  PVS_PARALLEL=8 PVS_ITERS=20 dotnet run -c Release --no-build --project Content.Benchmarks -- --quick-pvs 40
PVS_CSHARP_SHARED=1 dotnet run -c Release --no-build --project Content.Benchmarks -- --quick-pvs 40
```

`PvsQuickBench` навмисно падає з помилкою, якщо `PVS_NATIVE=2` не використав native cutover
на кожному тіку (наприклад, бібліотека не знайдена) або якщо `PVS_NATIVE=1` не виконав
жодної shadow-перевірки чи має mismatch.

### Збірка Linux x86_64 `.so`

`libpvs_core.so` зібрано з macOS крос-компіляцією Blood `0.0.23` з
`--target x86_64-unknown-linux-gnu` і sysroot від Ubuntu 22.04 (glibc 2.35, x86_64).
Оскільки Blood передає `--target` і власний `--ld-path`, для кросс-лінку достатньо обгорнути
`BLOOD_CC`, додавши `--sysroot` до виклику clang; sysroot має містити `usr/include`,
`usr/lib/x86_64-linux-gnu` (з `libc6-dev`), `usr/lib/gcc/x86_64-linux-gnu/11`
(з `libgcc-11-dev`), а також `lib -> usr/lib` і `lib64/ld-linux-x86-64.so.2`:

```sh
cat > /tmp/blood-linux-clang.sh <<'SH'
#!/bin/sh
exec /opt/homebrew/opt/llvm@20/bin/clang --sysroot=/path/to/ubuntu2204-sysroot "$@"
SH
chmod +x /tmp/blood-linux-clang.sh

BLOOD_CC=/tmp/blood-linux-clang.sh \
  blood build pvs_core --emit cdylib --emit-header pvs_core.h \
  --target x86_64-unknown-linux-gnu -o libpvs_core.so
```

Експорти ABI 3 `pvs_core_abi_version` (== 3), `pvs_core_plan_direct`,
`pvs_core_assemble_direct`, `pvs_core_plan_pack`, `pvs_core_assemble_pack`,
`pvs_core_plan_states` збираються без додаткових залежностей (лише `libc.so.6` /
`ld-linux-x86-64.so.2`, включно з `memcpy`). **Поточний `libpvs_core.so` у репозиторії ще
ABI 2** — перезбірка під Linux потребує Ubuntu 22.04 sysroot (на цьому macOS-хості його
немає). Попередня збірка ABI 2 перевірялася на цільовому Linux (`plan_pack` на фікстурі
давав 1212 байт).

## Потокобезпечність і паралельний cutover

Експортовані `plan_*`/`assemble_*` функції не мають глобального mutable-стану й витримують
одночасні виклики з кількох потоків за умови, що спільні вхідні дані (`meta`, `chunks`,
`contents`, pack) read-only, а `out`-буфери не перетинаються між викликами. `plan_direct`
більше не мутує `PvsData` (read-only), тому окремі `data_ptr` можуть навіть указувати на
незмінні/копійовані дані; C# комітить `LastSeen` уже після планування. C# cutover більше не
бере глобальний lock на нативні виклики (lock лишився лише на одноразове завантаження
бібліотеки) і при `sessions.Length >= 4` планує direct-сесії паралельно: у кожної сесії свій
pack, out-буфер і стековий `dataPtr`.

Перевірено локально: 8 потоків × 150 ітерацій `pvs_core_plan_direct` (з/без
`blood_thread_enter/leave`), TSan-харнес — 0 races/mismatch; `plan_pack` і `assemble_pack` —
8 потоків × 100 викликів; `direct_stress.py` перевіряє read-only, `-2` retry без змін даних,
вкладені budget-cut і паралельні виклики.

## Golden-фікстури

`fixtures/box-2p/`: `session-0.bin`/`session-1.bin` (GameState wire bytes, 57 900 байт;
обидві сесії містять UI-ціль із різним `Actors`), `session-*.pack`, `planner-0.pack`
(v2, 442 852 байти, SHA-256
`529a561796c21fd83ef079151cade26d7f021439a0ac70a6371d5b97272b524b`). Тести перевіряють:
- `planner_tests.blood` — golden `toSend` (150 індексів × 2 сесії), компактний формат
  `encode_plan_direct`, відсутність `.None` і різні стани для двох сесій;
- `wire_tests.blood` — побайтове складання `session-0.bin` із `session-0.pack` і
  `session-1.bin` із `session-1.pack`.

## Обмеження / наступні кроки

- Це draft; `net.pvs_native = 2` залишається експериментальним CVar-ом (default 0), не
  типовим шляхом для production. Після виправлень review потрібен повторний review перед
  будь-яким увімкненням на production (окремого дозволу користувача).
- Варто додати v2 golden-фікстурний тест для `ExpandPvsEvent`/рекурсивних груп і
  перевірити сценарії з кількома одночасними реальними клієнтами.
