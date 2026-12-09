ent-BluespaceArtilleryGenerator = генератор гармати "Новалісс"
    .desc = Задня частина гармати "Новалісс". З'єднайте його з фузором мультитулом.
ent-BluespaceArtilleryFusor = фузор гармати "Новалісс"
    .desc = Середня частина гармати "Новалісс". Споживає енергію для кожного пострілу.
ent-BluespaceArtilleryBore = ствол гармати "Новалісс"
    .desc = Передня частина гармати "Новалісс". Ніколи не стійте перед нею.
ent-BluespaceArtilleryCannon = гармата "Новалісс"
    .desc = Величезна гармата "Новалісс". Тримайтеся подалі від дула.
ent-ComputerBluespaceArtillery = консоль керування гарматою "Новалісс"
    .desc = Наводить, заряджає та стріляє з гармати "Новалісс".
ent-BluespaceArtilleryGeneratorMachineCircuitboard = плата генератора гармати "Новалісс"
ent-BluespaceArtilleryFusorMachineCircuitboard = плата фузора гармати "Новалісс"
ent-BluespaceArtilleryBoreMachineCircuitboard = плата стовбура гармати "Новалісс"
ent-BluespaceArtilleryConsoleCircuitboard = плата консолі гармати "Новалісс"
ent-CrateEngineeringBluespaceArtillery = ящик із платами гармати "Новалісс"
    .desc = Плати для гармати "Новалісс" та її консолі керування.
ent-BluespaceArtilleryLocator = локатор цілі гармати "Новалісс"
    .desc = Випромінює сигнал, на який може навестися консоль гармати "Новалісс".

ent-BluespaceArtilleryCannonWest = гармата "Новалісс"
    .desc = Величезна гармата "Новалісс". Тримайтеся подалі від дула.
ent-BluespaceArtilleryBeam = промінь гармати "Новалісс"
ent-BluespaceArtilleryImpact = влучання гармати "Новалісс"

bsa-ui-title = Керування гарматою "Новалісс"
bsa-ui-status = Стан: { $status }
bsa-status-unassembled = не зібрано
bsa-status-idle = готова до пострілу
bsa-status-charging = заряджається ({ $percent }%)
bsa-status-cooldown = перезарядка ({ $seconds } с)
bsa-ui-cannon = Клітинка фузора: X={ $x }, Y={ $y }. Гармата дивиться на { $dir }.
bsa-ui-offset-header = Відхилення від цілі
bsa-ui-offset-desc = Зсув пострілу вибраної гармати відносно цілі, у клітинках: X вправо, Y вгору. Максимум ±{ $max }. Змінюється, коли гармата готова.
bsa-ui-offset-x = X: { $value }
bsa-ui-offset-y = Y: { $value }
bsa-ui-offset-reset = Скинути
bsa-ui-tab = Гармата { $n }
bsa-ui-assemble-hint = Гармат немає. Натисніть [ + ], щоб зібрати з набору поруч.
bsa-ui-gps-header = Постріл по GPS / сигналу маяка
bsa-ui-gps-empty = Активних сигналів немає. Увімкніть видимість у GPS, щоб він з'явився тут.
bsa-ui-fire = Вогонь
bsa-ui-fire-confirm = Підтвердити!
bsa-dir-north = північ
bsa-dir-south = південь
bsa-dir-east = схід
bsa-dir-west = захід
bsa-dir-unknown = невідомо

bsa-link-buffered = Фузор збережено в буфері мультитула.
bsa-link-done = З'єднано з фузором.
bsa-link-no-buffer = Спершу використайте мультитул на фузорі.
bsa-link-cannon-buffered = Гармату збережено в буфері мультитула. Тепер використайте його на консолі.
bsa-link-cannon-no-buffer = Спершу використайте мультитул на гарматі.
bsa-link-cannon-done = Гармату підключено до консолі.
bsa-link-cannon-removed = Гармату від'єднано від консолі.
bsa-link-cannon-limit = До консолі вже підключено максимум гармат (5).
bsa-error-max-cannons = До консолі вже підключено максимум гармат (5).
bsa-link-cannon-far = Гармата занадто далеко від консолі.

bsa-assembled = Гармата "Новалісс" гуде, прокидаючись до життя.
bsa-disassembled = Гармата "Новалісс" розвалилася!
bsa-fizzle-no-power = Гармата втратила живлення, заряд розсіюється!
bsa-fizzle-target-lost = Ціль зникла, заряд розсіюється!

bsa-error-disabled = Гармату "Новалісс" вимкнено.
bsa-error-access-denied = У доступі відмовлено.
bsa-error-not-ready = Гармата "Новалісс" не готова до пострілу.
bsa-error-no-grid = Консоль має бути побудована на станції.
bsa-error-missing-part = Генератор, фузор і ствол мають бути в межах досяжності консолі.
bsa-error-duplicate-part = У межах досяжності кілька машин одного типу.
bsa-error-not-linked = Генератор і ствол мають бути з'єднані з фузором мультитулом.
bsa-error-alignment = Генератор, фузор і ствол мають стояти на трьох сусідніх клітинках у горизонтальну лінію (схід-захід), фузор посередині.
bsa-error-blocked = Гарматі потрібна зона 11×3 без стін, машин і людей. Консоль має стояти поза нею.
bsa-error-no-floor = Уся зона гармати 11×3 має мати підлогу.
bsa-error-no-power = Фузор без живлення. Перевірте АПЦ кімнати.
bsa-error-cannon-no-power = Гармата "Новалісс" без живлення. Перевірте АПЦ кімнати.
bsa-error-bad-config = Параметри вибуху гармати "Новалісс" налаштовано некоректно. Зверніться до адміністратора.
bsa-error-bad-target = Цей сигнал зник.

bsa-announce-sender = Гармата "Новалісс"
bsa-announce-charge = Гармата "Новалісс" заряджається! Не стійте на лінії вогню гармати.
bsa-announce-fire = Гармата "Новалісс" вистрілила по: { $target }

bsa-ui-mode-header = Режим пострілу
bsa-ui-mode-standard = Стандартний
bsa-ui-mode-sniper = Снайперський
bsa-ui-mode-standard-desc = Великий вибух із широким радіусом.
bsa-ui-mode-sniper-desc = Дуже потужний вибух з різким спадом: лише кілька тайлів навколо цілі.
