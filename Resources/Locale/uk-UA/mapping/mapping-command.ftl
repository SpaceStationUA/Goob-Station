cmd-mapping-desc = Створює або завантажує мапу й телепортує вас на неї.
cmd-mapping-help = Використання: mapping [MapID] [Path] [Grid]
cmd-mapping-server = Тільки гравці можуть використовувати цю команду.
cmd-mapping-error = Під час створення нової мапи сталася помилка.
cmd-mapping-success-load = Створено неініціалізовану мапу з файлу {$path} з ідентифікатором {$mapId}.
cmd-mapping-success = Створено неініціалізовану мапу з ідентифікатором {$mapId}.
cmd-mapping-warning = ПОПЕРЕДЖЕННЯ: На сервері використовується налагоджувальна збірка. Ви ризикуєте втратити свої зміни.


# дублює текст з команд завантаження/збереження мапи.
# I CBF зробити цей PR залежним від того.
cmd-mapping-failure-integer = {$arg} не є дійсним цілим числом.
cmd-mapping-failure-float = {$arg} не є дійсним дробовим числом.
cmd-mapping-failure-bool = {$arg} не є допустимим булевим значенням.
cmd-mapping-nullspace = Не можна завантажити на мапу 0.
cmd-hint-mapping-id = [MapID]
cmd-hint-mapping-path = [Шлях]
cmd-mapping-exists = Мапа {$mapId} уже існує.
cmd-mapping-try-grid = Не вдалося завантажити файл як мапу. Спроба завантажити файл як сітку...
cmd-mapping-success-load-grid = Завантажено неініціалізовану сітку з файлу {$path} на нову мапу з ID {$mapId}.
cmd-mapping-hint-grid = [Сітка]