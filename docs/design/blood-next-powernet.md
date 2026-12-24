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
