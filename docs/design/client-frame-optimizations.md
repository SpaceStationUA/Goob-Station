# Оптимізація клієнтського кадру Goob-Station

## Мета

Зменшити вартість клієнтського кадру без зміни геймплею, мережевої моделі чи
авторитетності сервера. Основні цілі:

- прибрати щокадрові повні сканування сутностей там, де система фактично не має
  активної роботи (батареї, зброя, шлунок, утилізація, торгові автомати);
- прибрати алокації з гарячих шляхів `Update`, `FrameUpdate` та оверлеїв
  (LINQ-ітератори, боксинг enum, тимчасові `HashSet`/`List`, рядки станів);
- зменшити вартість збору статус-іконок, не змінюючи правила видимості
  `ForceHideIcons`, привидів, stealth та власника;
- зберегти коректність таймерів, паузи сутностей, само-заряджання, травлення,
  Z-візуалізації предметів і кешів статус-іконок на обох сторонах;
- закріпити крайові випадки інтеграційними тестами та перевірками збірки
  Release/DebugOpt.

Початкова точка (Phase 0) — вимірювання на карті Delta з 40 мобами, 10 свічками,
60 вільними ручками, 2 ручками в руках гравця та 25 лампами у в'юпорті,
`1280x720`, клієнт `144 Hz`, серверний тік `20 Hz`.

## Гарантії для Steam і Wizard's Den

- **Чистий керований C#.** У змінених і нових файлах немає `unsafe`,
  `DllImport`, `NativeLibrary`, `Marshal`, `GCHandle`, рефлексії чи нового
  `CollectionsMarshal`. `RobustToolbox/` не змінюється.
- **Сумісність із Steam-збіркою.** Не додаються нові пакети, нативні залежності
  чи окремі кодові шляхи; оптимізації працюють у звичайному Release-клієнті й не
  впливають на пакування, запуск або детермінізм симуляції.
- **Сумісність із Wizard's Den / upstream.** Публічні контракти компонентів,
  систем, мережевих станів і подій збережені. Клієнт і сервер залишаються
  взаємозамінними: клієнтські системи лише прибирають зайву роботу й кешують
  результати в межах тіку, а сервер залишається джерелом істини для таймерів,
  заряду, травлення та стану утилізації.
- **Паритет поведінки.** `ForceHideIcons` все ще приховує іконки лише в інших
  сутностей і ніколи не ховає іконки локального гравця. Пауза сутностей
  зупиняє оновлення активних сканувань, а після зняття паузи оновлення
  відновлюється. Таймери торгових автоматів і утилізації завершуються і на
  сервері, і на клієнті. Z-візуалізація предметів застосовується, відновлює
  оригінальний спрайт і повторно застосовується після стану компонента.
- **Безпека життєвого циклу.** Усі нові активні набори та черги очищаються в
  `Shutdown`; оновлення не мутують колекцію, яку перебирають; відкладені
  додавання/видалення застосовуються в детермінованому порядку; тести
  проходять у `SandboxTest`.

## Прогрес продуктивності

Дані нижче взяті з перевірених логів `ClientQuickBench --quick-client delta`
для Phase 0, 1A, 1B і 2. Формат: `mean us / p99 us / alloc B/frame` для кадру,
`mean us / p99 us / alloc B/tick` для системних `Update`, `mean us / p99 us /
alloc B/f` для оверлеїв. `—` означає, що рядок не потрапив до top-20
відповідного звіту (для Phase 2 це нижче порогу `0.71 us` у normal та
`2.47 us` у resim).

### Загальний кадр (Scenario 1 і Scenario 4)

| Фаза | Scenario 1 `FrameUpdate`: mean / p99 / alloc | Scenario 4 combined: mean / p99 / alloc | Always-on steady passes sum (4 проходи) |
| --- | --- | --- | --- |
| Phase 0 | 405.27 / 1090.25 / 8672.0 | 2237.01 / 7593.42 / 99704.9 | 1831.74 / 6503.17 / 91032.9 (5 проходів) |
| Phase 1A | 363.02 / 712.17 / 8657.9 | 652.13 / 1980.75 / 19038.5 | 289.10 / 1268.58 / 10380.6 |
| Phase 1B | 252.74 / 412.33 / 5982.4 | 525.28 / 1318.09 / 6738.7 | 272.54 / 905.75 / 756.3 |
| Phase 2 | 233.32 / 678.67 / 5873.3 | 494.08 / 1459.17 / 6629.6 | 260.76 / 780.50 / 756.3 |

Бюджетні висновки Phase 2: combined `494.08 us` — це `3.0%` бюджету 60 Hz і
`7.1%` бюджету 144 Hz; p99 `1459.17 us` — `8.8%` і `21.0%` відповідно; GC
`6629.6 B/frame` дає `0.38 MB/s` при 60 Hz і `0.91 MB/s` при 144 Hz.

### Статус-іконки та оверлеї (Scenario 3)

| Прохід | Phase 0 | Phase 1A | Phase 1B | Phase 2 |
| --- | --- | --- | --- | --- |
| StatusIcon 144Hz (`[MIRRORED]` у Phase 0) | 303.26 / 811.54 / 86656.0 | 79.64 / 264.25 / 9633.5 | 67.48 / 156.58 / 9.2 | 60.22 / 121.92 / 9.2 |
| StatusIcon 100%TICK (`[PRODUCTION]`) | — | 230.45 / 602.29 / 67016.0 | 147.74 / 287.75 / 64.0 | 112.87 / 208.33 / 64.0 |
| LampGlow 144Hz | 678.11 / 3288.04 / 4312.0 (`[MIRRORED]`) | 137.99 / 836.58 / 683.1 | 138.21 / 652.58 / 683.1 | 132.27 / 554.46 / 683.1 |
| HeatHaze 144Hz | 69.34 / 195.54 / 0.0 (`[MIRRORED]`) | 70.78 / 166.92 / 0.0 | 66.11 / 95.71 / 0.0 | 67.63 / 99.92 / 0.0 |

Найгірший випадок 100% tick-refresh (поза steady-state бюджетом):

| Фаза | Виробничі проходи: mean / p99 / alloc | Разом із `FrameUpdate`: mean / p99 |
| --- | --- | --- |
| Phase 1A | 894.82 / 1663.79 / 71768.0 B/frame | 1257.85 / 2375.96 |
| Phase 1B | 773.50 / 1283.92 / 4816.0 B/frame | 1026.24 / 1696.25 |
| Phase 2 | 654.85 / 918.54 / 4816.0 B/frame | 888.17 / 1597.21 |

### Системні `Update` (Scenario 2)

Normal — звичайний 1-тіковий prediction; Resim — 4-тіковий burst resimulation.

| Система | Phase 0 normal | Phase 0 resim | Phase 1A normal | Phase 1A resim | Phase 1B normal | Phase 1B resim | Phase 2 normal | Phase 2 resim |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| BatterySystem | 30.74 / 34.00 / 0 | 126.34 / 227.92 / 0 | 15.43 / 15.58 / 0 | 64.23 / 86.58 / 0 | 32.60 / 52.83 / 0 | 125.87 / 160.25 / 0 | — | 3.59 / 4.29 / 0 |
| GunSystem | 14.04 / 14.96 / 0 | 55.33 / 65.79 / 0 | 7.43 / 7.67 / 0 | 28.90 / 37.29 / 0 | 13.82 / 14.25 / 0 | 54.09 / 59.29 / 0 | — | — |
| StomachSystem | 11.35 / 31.25 / 0 | 42.84 / 55.50 / 0 | 10.74 / 26.88 / 0 | 40.23 / 82.12 / 0 | 10.79 / 19.96 / 0 | 41.12 / 52.29 / 0 | — | — |
| DisposalUnitSystem | 9.43 / 9.83 / 0 | 36.35 / 47.00 / 0 | 10.38 / 11.88 / 0 | 39.82 / 58.42 / 0 | 5.66 / 5.88 / 0 | 21.42 / 22.21 / 0 | — | — |
| VendingMachineSystem | 5.43 / 5.92 / 0 | 21.17 / 35.83 / 0 | 4.69 / 4.83 / 0 | 19.17 / 50.62 / 0 | 4.41 / 4.54 / 0 | 17.83 / 18.29 / 0 | — | — |
| InstrumentSystem | 3.55 / 16.58 / 1752 | — | 3.94 / 28.92 / 1992 | — | 2.64 / 3.00 / 1920 | — | 2.81 / 3.38 / 0 | — |
| TrayScannerSystem | 2.06 / 2.42 / 416 | — | 2.24 / 2.46 / 448 | — | 2.21 / 2.62 / 416 | — | — | — |
| PinpointerSystem | — | 5.68 / 6.08 / 432 | — | 5.26 / 10.54 / 432 | — | 4.96 / 5.21 / 432 | 0.71 / 0.75 / 0 | — |
| ContentEyeSystem | 5.43 / 2.29 / 224 | — | — | 4.55 / 6.79 / 224 | — | 4.93 / 6.88 / 224 | 0.74 / 0.83 / 32 | 2.95 / 3.54 / 32 |

Окремо в Scenario 1 `FrameUpdate` `ContentEyeSystem` змінився так:
`1.48 us / 224 B` (Phase 0) -> `0.98 / 224` (Phase 1A) -> `1.15 / 224`
(Phase 1B) -> `0.78 / 32` (Phase 2).

## Причини та рішення

### 1. `ForceHideIcons` і `RaiseLocalOrdered`: пастка 67 KB/тік

У Phase 0 `ForceHideIconsSystem` підписувався на `GetStatusIconsEvent` як
глобальний обробник із `SubscribeLocalEvent(after: [typeof(GhoulSystem)])`.
Через це кожен виклик `GetStatusIconsEvent` ішов через впорядковану диспетчеризацію
`RaiseLocalOrdered`: на кожній сутності й кожному тіку створювалися службові
структури впорядкування та копії списків. На 100% tick-refresh це давало `230.45 us` і
`67 016 B/frame` (Phase 1A), а сам оверлей у Phase 0 — `303.26 us` і
`86 656 B/frame`.

Рішення:

- перевірка `ForceHideIconsComponent` перенесена безпосередньо в
  `StatusIconSystem.GetStatusIcons` (лише для `uid != _playerManager.LocalEntity`);
- `ForceHideIconsSystem` більше не підписується на подію й не створює
  впорядкованого обробника;
- `StatusIconOverlay` отримав кеш на тік (`Dictionary<EntityUid, List<StatusIconData>>`
  із пулом списків), ключ кешу — `CurTick`, viewer і `viewerIsGhost`;
- `GetStatusIcons` пише в переданий список без створення нового списку;
- `IsVisible` використовує закешовані `EntityQuery`, а `StatusIconOverlay` один
  раз рахує `maxIconHeight` і не викликає повторно `GetLocalBounds`;
- сортування іконок виконується один раз при заповненні кешу, а не на кожному
  кадрі.

Результат: `StatusIcon 144Hz` — `60.22 us / 121.92 p99 / 9.2 B/frame`;
`100%TICK` — `112.87 us / 208.33 p99 / 64.0 B/frame`. Тест
`ForceHideIconsAndStatusOverlayCacheStayConsistent` перевіряє, що локальний
гравець бачить свої іконки, прихований віддалений — ні, а кеш оверлея
узгоджується з видаленням/поверненням `ForceHideIcons` і зміною кількості
сутностей.

### 2. `InstrumentSystem`: LINQ на кожному тіку -> `1920 B/tick`

У `InstrumentSystem.Update` гарячий шлях використовував
`instrument.MidiEventBuffer.TakeWhile(...).Take(max).ToArray()`. Ітератори
LINQ і тимчасова колекція створювали ~`1.9 KB` на тік для кожного активного
інструмента: Phase 0 — `3.55 us / 1752 B/tick`, Phase 1A — `3.94 us / 1992 B/tick`,
Phase 1B — `2.64 us / 1920 B/tick`.

Рішення: цикл по індексу з попереднім підрахунком `eventCount` і створенням
масиву точної довжини, без LINQ та без зайвих ітераторів. Phase 2:
`2.81 us / 3.38 p99 / 0 B/tick`.

### 3. `PinpointerSystem`: боксинг enum і робота під час resimulation

`PinpointerSystem` передавав `PinpointerLayers.Screen` як ключ у
`LayerMapTryGet`/`LayerSetRotation`/`LayerSetState`, що боксувало enum у
`object` на кожному тіку. Стан вибирався через
`component.DistanceToTarget.ToString().ToLower()` — ще один рядок і алокація.
Крім того, `Update` виконувався на кожному prediction-тіку, включно з
resimulation. Це давало `432 B/tick` і `5.68 us` у Phase 0 (resim).

Рішення:

- кешований `object`-ключ `ScreenLayerKey` і `RSI.StateId` статичні поля для
  `unknown/reached/close/medium/far`;
- `switch` замість `ToString().ToLower()`;
- кешований індекс шару, `LayerSetRotation`/`LayerSetRsiState` за індексом;
- вихід із `Update`, якщо `!_timing.IsFirstTimePredicted`;
- запис повороту лише за реальної зміни кута.

Результат: Phase 2 normal — `0.71 us / 0.75 p99 / 0 B/tick`; рядок зник із
top-20 resimulation (було `4.96 us / 432 B` у Phase 1B).

### 4. `TrayScannerSystem`: `HashSet` та ітератори на кожному тіку

Кожен тік створювався новий `HashSet<Entity<SubFloorHideComponent>>` і
викликався `_hands.EnumerateHands(player.Value)` з ітератором та повторними
пошуками контейнерів. Це коштувало `416–448 B/tick` і `2.06–2.24 us` у
Phase 0–1B.

Рішення: багаторазовий `_inRange`, кешовані `EntityQuery` (`Transform`,
`TrayScanner`, `Hands`, `SubFloorHide`), прямий доступ до контейнера руки через
`ContainerSlot` замість ітератора `EnumerateHands` і ранній вихід, коли сканер
не активний і немає `TrayRevealedComponent`. У Phase 2 рядок більше не входить
до top-20.

### 5. `SharedHandsSystem.Relay`: `EnumerateHeld`

`CoreRelayEvent` раніше перебирав усі руки через `EnumerateHeld` (ітератор і
пошук по словнику рук) для кожної relay-події. Додано швидкий шлях: спочатку
активна рука береться напряму з контейнера (`ContainerSystem.TryGetContainer`),
і лише за її відсутності перебирається `SortedHands` з індексом. Це прибирає
алокації ітератора з гарячих relay-подій рук; відповідні HUD-компоненти
(`HandsContainer`, `HandsUIController`) також оновлюються без зайвих списків.

### 6. Idle-сканування в `Update`: Battery, Gun, Stomach, Disposal, Vending

У Phase 0–1B ці системи щотіку робили повний `EntityQueryEnumerator` по всіх
компонентах, навіть коли жодна сутність не мала активної роботи:

- `SharedBatterySystem.Update` перебирав усі `BatterySelfRechargerComponent` і
  `BatteryComponent` (Phase 0: `30.74 us` normal / `126.34 us` resim).
- `SharedGunSystem.UpdateBattery`/`UpdateBallistic` перебирали всі
  `BatteryAmmoProviderComponent` і `BallisticAmmoSelfRefillerComponent`
  (Phase 0: `14.04 / 55.33 us`).
- `StomachSystem.Update` перебирав усі `StomachComponent`, `OrganComponent`,
  `SolutionContainerManagerComponent` і створював `new Solution()` та
  `new RemQueue` (Phase 0: `11.35 / 42.84 us`).
- `SharedDisposalUnitSystem.Update` перебирав усі `DisposalUnitComponent`
  (Phase 0: `9.43 / 36.35 us`).
- `SharedVendingMachineSystem.Update` перебирав усі `VendingMachineComponent`
  (Phase 0: `5.43 / 21.17 us`).

Рішення:

- **Battery**: активні множини `_activeBatteries`/`_activeRechargers`, які
  оновлюються на старті, `RefreshChargeRate`, `SetChargeCooldown`, після
  обробки стану, видалення компонента й завершення cooldown. Під час
  `Update` зміни збираються в `_pendingBatteryUpdates`/`_pendingRechargerUpdates`,
  видалення — у `_batteryRemovals`/`_rechargerRemovals`, а потім
  застосовуються після обходу. `Shutdown` очищає всі структури. Окремо
  захищено випадок `NetSyncEnabled == false`: `OnStartup` завжди викликає
  `TrackBattery`, тож батарея не губиться поза активним набором.
- **Gun**: активний набір `_activeBatteryAmmo` для `BatteryAmmoProviderComponent`
  з ненульовим `NextUpdate`; ранній вихід `UpdateBallistic`, якщо немає
  `BallisticAmmoSelfRefillerComponent`; прибирання через `ComponentRemove`.
- **Stomach**: активний набір `_activeStomachs`; багаторазові
  `_transferSolution` і `_expiredDeltas`; `NextUpdate` виставляється при
  першому додаванні реагенту; видалення з активного набору виконуються до
  відкладених додавань (виправлено порядок `Flush`: removals -> pending adds);
  `Shutdown` очищає все.
- **Disposal**: `_activeDisposals` лише для юнітів із
  `NextPressurized`/`NextFlush`/`Engaged`/не-`Ready`; клієнт оновлює трекінг у
  `OnHandleState`; під час `Update` відкладені зміни йдуть у
  `_pendingDisposalUpdates` і застосовуються після видалень; `Shutdown` чистить
  колекції.
- **Vending**: `_activeVendors` для таймерів `Ejecting`/`Denying`/
  `DispenseOnHitCoolingDown` на клієнті (сервер зберігає активність для
  авторитетної обробки); `RefreshVendorTracking` під час `Update` пише в
  `_pendingVendorUpdates`; `Shutdown` чистить стан.

Результат Phase 2: battery — `3.59 us / 4.29 p99 / 0 B` у resimulation і поза
top-20 normal; gun/stomach/disposal/vending — поза top-20 як у normal, так і в
resimulation (0 B/tick). Тести `BatteryActiveTrackingHandlesFullPauseAndRechargeResume`,
`StomachDigestionIsDelayedThenTransfersAndDeactivates`,
`VendingTimersCompleteOnServerAndClient` та
`DisposalTimersCompleteOnServerAndClient` перевіряють паузу/відновлення,
затримку травлення й завершення таймерів на сервері та клієнті.

### 7. Z-візуалізація предметів

`CEClientZLevelsSystem` тримає активний набір піднятих предметів
`_activeZItems`, щоб не торкатися спрайтів щокадрово. `CEZItemPhysicsComponent`
має `AutoGenerateComponentState(true, fieldDeltas: true)`, тому після обробки
стану подія `AfterAutoHandleStateEvent` повертає предмет в активний набір, якщо
`LocalPosition > 0` або візуалізація вже застосована. Коли предмет опускається
до `LocalPosition <= 0`, `DriveItemVisuals` відновлює `NoRotation`, offset і
draw depth та знімає трекінг. Тест `ZLevelItemVisualsApplyAndRestore`
перевіряє застосування висоти `0.5`, відновлення при `0`, повторне застосування
через подію стану для `0.25` і коректні значення спрайта.

## Крайові випадки та регресійні тести

Новий `Content.IntegrationTests/Tests/_Pirate/ClientFrameOptimizationsTest.cs`
містить шість тестів:

1. `ForceHideIconsAndStatusOverlayCacheStayConsistent` — локальний гравець
   зберігає іконки, віддалений прихований втрачає, після зняття компонента
   повертає; кеш `StatusIconOverlay` стабільний у межах тіку й оновлюється на
   наступному.
2. `BatteryActiveTrackingHandlesFullPauseAndRechargeResume` — пауза не дає
   активному скану оновити стан до `Full`, після зняття паузи стан стає `Full`;
   self-recharger після `SetChargeCooldown` знімає заряд і відновлює
   `ChargeRate` після `NextAutoRecharge`.
3. `StomachDigestionIsDelayedThenTransfersAndDeactivates` — реагенти не
   потрапляють у кров до `DigestionDelay`, потім переносяться, а порожній
   шлунок виходить з активного набору (`NextUpdate` більше не змінюється).
4. `VendingTimersCompleteOnServerAndClient` — `Deny`/`TryEjectVendorItem`
   створюють таймери, клієнт отримує активні `DenyEnd`/`EjectEnd`, після
   завершення обидві сторони бачать `Denying=false`, `Ejecting=false`,
   `NextItemToEject=null`.
5. `DisposalTimersCompleteOnServerAndClient` — `ManualEngage` створює
   `NextFlush`, клієнт бачить `Engaged` і таймер, після flush обидві сторони
   бачать `Engaged=false`, `NextFlush=null` і стан `Ready`.
6. `ZLevelItemVisualsApplyAndRestore` — застосування, відновлення й повторне
   застосування Z-візуалізації предмета.

Усі тести написані без `unsafe`, нативних викликів, рефлексії чи прямого
доступу до приватних полів. Фільтр перевірки:
`FullyQualifiedName~ClientFrameOptimizationsTest|FullyQualifiedName~SandboxTest`.

## Перевірка та відтворення

Приклади команд (у середовищі з `DOTNET_CLI_HOME=$HOME`; у перевірці нижче
використовувався `DOTNET_CLI_HOME=/Users/daniilmiroshnykov`):

```bash
DOTNET_CLI_HOME=/Users/daniilmiroshnykov dotnet build Content.IntegrationTests/Content.IntegrationTests.csproj -c Release --no-restore
DOTNET_CLI_HOME=/Users/daniilmiroshnykov dotnet build Content.Benchmarks/Content.Benchmarks.csproj -c Release --no-restore
DOTNET_CLI_HOME=/Users/daniilmiroshnykov dotnet test Content.IntegrationTests/Content.IntegrationTests.csproj -c Release --no-build --filter "FullyQualifiedName~ClientFrameOptimizationsTest|FullyQualifiedName~SandboxTest" -- NUnit.MapWarningTo=Failed
```

DebugOpt (для чистого DebugOpt потрібен restore, бо assets можуть містити
Release-конфігурацію):

```bash
DOTNET_CLI_HOME=/Users/daniilmiroshnykov dotnet restore Content.IntegrationTests/Content.IntegrationTests.csproj
DOTNET_CLI_HOME=/Users/daniilmiroshnykov dotnet build Content.IntegrationTests/Content.IntegrationTests.csproj -c DebugOpt --no-restore
DOTNET_CLI_HOME=/Users/daniilmiroshnykov dotnet test Content.IntegrationTests/Content.IntegrationTests.csproj -c DebugOpt --no-build --filter "FullyQualifiedName~ClientFrameOptimizationsTest|FullyQualifiedName~SandboxTest" -- NUnit.MapWarningTo=Failed
```

Фінальний Release-замір повного профілю:

```bash
DOTNET_CLI_HOME=/Users/daniilmiroshnykov dotnet run --project Content.Benchmarks/Content.Benchmarks.csproj -c Release --no-build -- --quick-client delta
```

Додаткові перевірки:

```bash
python3 Tools/check_crlf.py
git diff --check
git status --short
```

Очікування: обидві збірки Release і DebugOpt — `0 Error(s)` і без нових
попереджень у змінених/нових файлах; обидва запуски фільтра
`ClientFrameOptimizationsTest|SandboxTest` — `Passed: 7, Failed: 0`; усі нові
файли з LF; `check_crlf.py` завершується з кодом `0`; `git diff --check` без
помилок; у змінених і нових C#-файлах немає заборонених API.
