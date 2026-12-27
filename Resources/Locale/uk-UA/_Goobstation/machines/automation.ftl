# Robotic Arm

signal-port-name-input-machine = Предмет: Вхідний пристрій
signal-port-description-input-machine = Слот автоматизації пристрою для вилучення предметів замість підбирання їх із підлоги.
signal-port-name-output-machine = Предмет: Вихідний пристрій
signal-port-description-output-machine = Слот автоматизації пристрою для вставляння предметів замість розміщення їх на підлозі.
signal-port-name-item-moved = Предмет переміщено
signal-port-description-item-moved = Сигнальний порт, який отримує імпульс після переміщення предмета цією рукою.
signal-port-name-automation-slot-filter = Предмет: Слот фільтра
signal-port-description-automation-slot-filter = Слот автоматизації для фільтра пристрою автоматизації.

# Подрібнювач реагентів
signal-port-name-automation-slot-beaker = Предмет: Слот мензурки
signal-port-description-automation-slot-beaker = Слот автоматизації для мензурки пристрою, що працює з рідинами.
signal-port-name-automation-slot-input = Предмет: Вхідні предмети
signal-port-description-automation-slot-input = Слот автоматизації для зберігання вхідних предметів пристрою.

# Пакувальник
signal-port-name-automation-slot-board = Предмет: Слот плати
signal-port-description-automation-slot-board = Слот автоматизації для мікросхеми пакувальника.
signal-port-name-automation-slot-materials = Предмет: Сховище матеріалів
signal-port-description-automation-slot-materials = Слот автоматизації для вставки матеріалів у сховище пристрою.

# Сміттєпровід
signal-port-name-flush = Змити
signal-port-description-flush = Сигнальний порт для перемикання механізму змиву сміттєпроводу.
signal-port-name-eject = Викинути
signal-port-description-eject = Сигнальний порт для викидання вмісту сміттєпроводу.
signal-port-name-ready = Готовий
signal-port-description-ready = Сигнальний порт, який отримує імпульс після повного нагнітання тиску в сміттєпроводі.

# Контейнер
signal-port-name-automation-slot-storage = Предмет: Сховище
signal-port-description-automation-slot-storage = Слот автоматизації для інвентарю контейнера.
signal-port-name-storage-inserted = Вставлено
signal-port-description-storage-inserted = Сигнальний порт, який отримує імпульс після вставляння предмета в контейнер.
signal-port-name-storage-removed = Вилучено
signal-port-description-storage-removed = Сигнальний порт, який отримує імпульс після вилучення предмета з контейнера.

# Факс
signal-port-name-automation-slot-paper = Предмет: Папір
signal-port-description-automation-slot-paper = Слот автоматизації для лотка з папером факсу.
signal-port-name-fax-copy = Копіювати факс
signal-port-description-fax-copy = Сигнальний порт для копіювання паперу в факсі.

# Конструктор / Інтерактор
signal-port-name-machine-start = Старт
signal-port-description-machine-start = Сигнальний порт для одноразового запуску пристрою.
signal-port-name-machine-autostart = Автозапуск
signal-port-description-machine-autostart = Сигнальний порт для керування автоматичним запуском після завершення.
signal-port-name-machine-started = Запущено
signal-port-description-machine-started = Сигнальний порт, який отримує імпульс після запуску пристрою.
signal-port-name-machine-completed = Завершено
signal-port-description-machine-completed = Сигнальний порт, який отримує імпульс після завершення роботи пристрою.
signal-port-name-machine-failed = Невдача
signal-port-description-machine-failed = Сигнальний порт, який отримує імпульс після невдалого запуску пристрою.

# Інтерактор
signal-port-name-automation-slot-tool = Предмет: Інструмент
signal-port-description-automation-slot-tool = Слот автоматизації для інструмента, який тримає інтерактор.

# АвтоДок
signal-port-name-automation-slot-autodoc-hand = Предмет: Рука АвтоДока
signal-port-description-automation-slot-autodoc-hand = Слот автоматизації для органу/частини/тощо, що утримуються АвтоДоком; використовується інструкціями STORE ITEM / GRAB ITEM.
signal-port-name-automation-slot-gas-tank = Предмет: Газовий балон
signal-port-description-automation-slot-gas-tank = Слот автоматизації для газового балона.

# Радіаційний колектор.

# Радіаційний колектор
signal-port-name-rad-empty = Порожній
signal-port-description-rad-empty = Сигнальний порт встановлюється на ВИСОКИЙ, якщо бак відсутній або тиск нижчий за 33%, інакше — НИЗЬКИЙ.
signal-port-name-rad-low = Низький
signal-port-description-rad-low = Сигнальний порт встановлюється на ВИСОКИЙ, якщо тиск у баку нижчий за 66%, інакше — НИЗЬКИЙ.
signal-port-name-rad-full = Повний
signal-port-description-rad-full = Сигнальний порт установлюється на ВИСОКИЙ, якщо тиск у баку вищий за 66%, інакше — НИЗЬКИЙ.
signal-port-name-alt-interact = Режим альтернативної взаємодії
signal-port-description-alt-interact = Сигнальний порт для перемикання режиму альтернативної взаємодії або встановлення його на ВИСОКИЙ/НИЗЬКИЙ рівень.
signal-port-name-lathe-print = Надрукувати останній рецепт
signal-port-description-lathe-print = Сигнальний порт, що друкує останній заданий рецепт після імпульсу.
signal-port-name-powered = Живлення
signal-port-description-powered = Цей порт подає ВИСОКИЙ або НИЗЬКИЙ сигнал залежно від живлення пристрою.
signal-port-name-plumbing-input = Трубопровід: Вхід
signal-port-description-plumbing-input = Слот автоматизації трубопроводу для закачування рідин усередину.
signal-port-name-plumbing-output = Трубопровід: Вихід
signal-port-description-plumbing-output = Слот автоматизації трубопроводу для відкачування рідин назовні.
signal-port-name-plumbing-dispenser = Трубопровід: Дозатор
signal-port-description-plumbing-dispenser = Слот автоматизації трубопроводу для закачування або відкачування рідин із мензурки дозатора.
signal-port-name-automation-slot-bottles = Предмет: Слот для пляшок
signal-port-description-automation-slot-bottles = Слот автоматизації для пляшечки з пігулками або рідиною ChemMaster