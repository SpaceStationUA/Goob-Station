roles-antag-spy-name = Шпигун
roles-antag-spy-objective = Викрадайте спорядження на замовлення та виконайте особисту місію.
admin-verb-text-make-spy = Зробити шпигуном
admin-verb-make-spy = Дати гравцеві роль шпигуна й доступ до спільних замовлень через КПК.
role-subtype-spy = Шпигун
spy-round-end-agent-name = шпигун
guide-entry-spies = Шпигуни
spies-title = Шпигуни
spies-description = На станцію проникли шпигуни. Хто з них першим добереться до цілі?

spy-uplink-examine-message =
    У цьому КПК є [bolditalic]шпигунський аплінк[/bolditalic].
    Щоб відкрити його, натисніть [color=lime][bolditalic]«Шпигунський аплінк»[/bolditalic][/color] у налаштуваннях КПК.
spy-uplink-pda-button = Відкрити шпигунський аплінк
spy-uplink-steal-verb = Сканувати ціль
spy-uplink-refresh-time = До оновлення замовлень — { $time }
spy-uplink-title = Шпигунський аплінк
spy-uplink-flavor = Нагороду отримає той, хто першим виконає замовлення.
spy-uplink-claimed = Замовлення виконано!
spy-uplink-cant-claim = Замовник не довіряє це завдання працівникам вашої посади чи відділу.
spy-uplink-reward = Нагорода — { $reward }
spy-uplink-description-label = { $desc }
spy-uplink-collect-reward = Забрати нагороду
spy-uplink-bounties = Замовлення
spy-uplink-rewards = Нагороди
spy-uplink-select-reward = Обрати нагороду
spy-uplink-no-rewards = Нагород поки немає.
spy-uplink-steal-fail = Аплінк блимає червоним. Ціль «{ $target }» не підходить для жодного доступного замовлення.
spy-uplink-new = Встановити шпигунський аплінк
pda-bound-user-interface-show-spy-uplink-title = Шпигунський аплінк
pda-bound-user-interface-show-spy-uplink-description = Переглянути замовлення та забрати нагороди.
spy-uplink-ammo-name = Боєприпаси
spy-uplink-ammo-desc = Виберіть один варіант зі списку боєприпасів.

spy-role-claimed-bounties = Виконано замовлень — [color=red]{ $amount }[/color].
spy-role-greeting =
    Ви шпигун!
    Під прикриттям звичайного члена екіпажу викрадайте цінне спорядження станції.
    Усі шпигуни бачать ті самі замовлення. Випередьте суперників!
    Якщо вас упіймають або вб’ють, роботодавець заперечуватиме будь-який зв’язок із вами.
    Успіхів, агенте.
spy-role-briefing-short = Ви шпигун. Викрадайте спорядження станції на замовлення, доки вас не випередили суперники.
spy-role-uplink-pda-short =
    У налаштуваннях рінгтона КПК введіть ноти [color=lightgray]{ $code }[/color] і натисніть «Встановити», щоб розблокувати або заблокувати шпигунський аплінк.
    Після розблокування відкрийте аплінк у налаштуваннях КПК. Скануйте цілі, натискаючи на них із КПК у руці.
    Загубили пристрій? Візьміть інший КПК і встановіть аплінк через контекстне меню.
spy-role-no-uplink-short =
    У вас немає аплінка. Візьміть будь-який КПК і встановіть шпигунський аплінк через контекстне меню.
spy-bounty-default-name = Викрадіть предмет «{ $item }»
spy-bounty-default-desc = Підійде будь-який предмет типу «{ $item }».
spy-bounty-security-belt-desc = Підійде звичайний пояс СБ, розвантажувальний жилет СБ або пояс корпоративного дзюдо. Вміст можна залишити.
spy-bounty-security-gloves-desc = Підійдуть обидва варіанти рукавиць для затримань. Шукай їх у кейсі ближнього бою інструктора СБ або в автоматі SecTech після застосування емага.
spy-bounty-specific-desc = Знайдіть на станції «{ $item }». Нові копії не підійдуть.
spy-bounty-organ-name = { CAPITALIZE($organ) } — { $uid }
spy-bounty-organ-desc = Скануйте ціль «{ $uid }» ({ $job }). Замовлення на орган або кінцівку «{ $organ }».

ent-MindRoleSpy = Роль шпигуна
    .desc = { ent-BaseMindRole.desc }
ent-SpyRandomObjective = Імпровізуйте
    .desc = Спробуйте виконати це завдання під прикриттям.
ent-SpySurviveObjective = Виживіть
    .desc = Залиштеся живими до кінця зміни. Евакуюватися до ЦК необов’язково.
ent-SpyEscapeShuttleObjective = Евакуюйтеся до ЦК живими та без кайданків
    .desc = На місці вас чекатиме наш агент.
ent-SpyDieObjective = Загиньте зі славою
    .desc = Не переживіть цю зміну.
ent-SpyHijackShuttleObjective = Захопіть евакуаційний шатл
    .desc = Подбайте, щоб на борту не лишилося вільних членів екіпажу, вірних НаноТрейзен. Агентів Синдикату, інших ворогів корпорації та заручників у кайданках можна залишити живими.
