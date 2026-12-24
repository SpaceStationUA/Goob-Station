# pvs_core (Blood)

Нативне ядро доставки стану для PVS (див. `docs/design/pvs-baseline.md`).

## Поточний стан (перша версія)

`pvs_core` реалізує повний експериментальний cutover-шлях (`net.pvs_native = 2`) і
shadow-режим (`net.pvs_native = 1`):

- `planner.blood` — планування PVS `toSend` і дій на сутність (повний стан / дельта);
- `direct.blood` — прямий pointer-based планувальник: читає `PvsMetadata`/`PvsData` з
  некерованої пам'яті C# без щотікової серіалізації метаданих і повертає компактний план;
- `wire.blood` — збирання `GameState` wire-байтів, NetSerializer-сумісно;
- `export.blood` — C ABI для C# інтеграції в `RobustToolbox`;
- C# cutover будує `EntityState` один раз на спільний ключ `(entity, action, baseTick)` й
  переюзає його між сесіями (для сутностей без `MetaDataFlags.SessionSpecific`).

## C ABI

```c
uint32_t pvs_core_abi_version(void); // == 2
int64_t pvs_core_plan_pack(const uint8_t *pack, size_t pack_len, uint8_t *out, size_t out_len);
int64_t pvs_core_assemble_pack(const uint8_t *pack, size_t pack_len, uint8_t *out, size_t out_len);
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
якщо `out` замалий. `pvs_core_plan_direct` при `-2` відновлює змінений `PvsData.LastSeen`, тому
повторний виклик з більшим буфером безпечний.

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

## Швидкість (локально, 40 гравців, `PVS_PARALLEL=8`, 20 ітерацій)

| Режим | StaticTick | Static alloc | DirtyTick | Dirty alloc | gen0 (dirty) |
|---|---:|---:|---:|---:|---:|
| baseline C# (`native=0`) | 7.29 мс | 1.16 МБ | 101.32 мс | 27.89 МБ | 4.80 |
| Blood cutover (`native=2`) | 7.35 мс | 1.21 МБ | **68.54 мс** | **16.43 МБ** | **2.75** |

`StaticTick` практично зрівнявся з baseline; на `DirtyTick` cutover швидший ~1.5× і дає на
~11.5 МБ менше алокацій на тік.

### Оптимізація малих/статичних сесій

Після профілювання 3-клієнтського Box на слабкому сервері прибрано фіксовані накладні витрати
cutover-у:

- `BinaryWriter` замінено на прямий запис у переюзний `byte[]` (`BinaryPrimitives`/масове
  копіювання індексів), а chunk-таблицю винесено з pack у C-сумісні масиви (`ABI 2`), щоб Blood
  читав її напряму без щотікової серіалізації/парсингу/алокацій `Vec` на кожен чанк;
- три окремі `Parallel.For` на тік замінено на послідовні цикли для малих сесій/задач
  (пороги: 4 сесії, 32 задачі станів), паралельність лишилася для великих навантажень.

Локальний `--quick-pvs 3` (Box, `PVS_PARALLEL=2`, `PVS_ITERS=100`, повний `SendGameStates` з
dummy-сесіями; два послідовні прогони):

| Режим | StaticTick | DirtyTick |
|---|---:|---:|
| baseline C# (`native=0`) | 1.18–1.21 мс | 20.3–20.5 мс |
| Blood cutover (`native=2`) | **1.02 мс** | **13.0–14.2 мс** |

Тобто на малому статичному сценарії cutover тепер швидший за baseline (~15%), а на dirty —
~35%; `toSendTotal`/`uniqueEntities` на 3 гравцях збігаються з baseline (`5262`/`4587`).

## Коректність

- `toSend` у mode2 збігається з baseline поелементно (`101444` входів / `41753` унікальних
  сутностей на 40 гравцях).
- Байтова перевірка `GameState` на 8 гравцях (23 тіки × 8 сесій, 28 624 фрагменти `EntityState`):
  порядок сутностей і всі детерміновані фрагменти збігаються байт-в-байт. Відрізняються лише
  сутності з випадковими `NetUserId` dummy-сесій (`MindComponent_AutoState` тощо) — вони
  різняться й між двома прогонами baseline.
- Реальний локальний сервер+клієнт у режимі `net.pvs_native = 2` перевірено вручну: гра
  запускається, взаємодія працює.

## Команди

```sh
cd tools/native/pvs-core

blood check
blood test

# Збірка нативної бібліотеки + C-заголовка
blood build pvs_core --emit cdylib --emit-header pvs_core.h -o libpvs_core.dylib

# C# P/Invoke перевірка на planner-фікстурі
cd ../..
dotnet run -c Release --no-build --project Content.Benchmarks -- \
  --native-plan-test tools/native/pvs-core/fixtures/box-2p/planner-0.pack \
  tools/native/pvs-core/libpvs_core.dylib

# Фокусні тести direct ABI 2: batch/per-session parity, expand/override/force,
# бюджет/видимість, -2 rollback/retry і паралельні виклики.
python3 tools/native/pvs-core/tests/direct_stress.py \
  tools/native/pvs-core/libpvs_core.dylib --threads 8 --iters 30
python3 tools/native/pvs-core/tests/direct_stress.py \
  tools/native/pvs-core/libpvs_core.dylib --threads 4 --iters 10 --enter
```

Blood `0.0.22` встановлено в `~/.blood/bin/blood`. На macOS потрібен Homebrew LLVM clang:

```sh
export PATH="$HOME/.blood/bin:$PATH"
export BLOOD_CC=/opt/homebrew/opt/llvm@20/bin/clang
```

### Збірка Linux x86_64 `.so`

`libpvs_core.so` зібрано з macOS крос-компіляцією Blood `0.0.22` з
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

Бінарник перевірено на цільовому Linux: `pvs_core_abi_version()` повертає `2`,
`pvs_core_plan_pack` на `fixtures/box-2p/planner-0.pack` дає `1212` байт; залежності лише
`libc.so.6`/`ld-linux-x86-64.so.2`, максимальна потрібна версія glibc — `GLIBC_2.34`.

## Потокобезпечність і паралельний cutover

Експортовані `plan_*`/`assemble_*` функції не мають глобального mutable-стану й витримують
одночасні виклики з кількох потоків за умови, що спільні вхідні дані (`meta`, `chunks`,
`contents`, pack) read-only, а mutable-буфери (`PvsData` конкретної сесії, `out`) не
перетинаються між викликами. C# cutover більше не бере глобальний lock на нативні виклики
(lock лишився лише на одноразове завантаження бібліотеки) і при `sessions.Length >= 4`
планує direct-сесії паралельно: у кожної сесії свій pack, out-буфер і стековий `dataPtr`.

Перевірено локально: 8 потоків × 150 ітерацій `pvs_core_plan_direct` (з/без
`blood_thread_enter/leave`), TSan-харнес на 4/8 потоках — 0 races/mismatch; `plan_pack` і
`assemble_pack` — 8 потоків × 100 викликів; `-2` retry повертає `LastSeen` і після
повтору дає ідентичний план. На 8 і 40 гравцях з expand/overrides session hashes `toSend`
збігаються з baseline.

## Golden-фікстури

`fixtures/box-2p/`: `session-0.bin`/`session-1.bin` (GameState wire bytes, 57 755 байт),
`session-*.pack`, `planner-0.pack` (v1, SHA-256 `91d00df3…0f0ccf6`). Тести перевіряють:
- `planner_tests.blood` — golden `toSend` (150 індексів × 2 сесії) і компактний формат
  `encode_plan_direct`;
- `wire_tests.blood` — побайтове складання `session-0.bin` із `session-0.pack`.

## Обмеження / наступні кроки

- Це перша робоча версія; `net.pvs_native = 2` залишається експериментальним CVar-ом (default 0),
  а не типовим шляхом для продакшену.
- Варто додати окремий v2 golden-фікстурний тест для `ExpandPvsEvent`/рекурсивних груп і
  перевірити сценарії з кількома одночасними реальними клієнтами.
