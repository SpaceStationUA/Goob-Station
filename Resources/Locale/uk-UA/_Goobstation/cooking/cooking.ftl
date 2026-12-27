## Prep surface

food-prep-verb = Приготувати їжу
food-prep-nothing = Із того, що є на дошці, нічого не приготувати.
food-prep-start = Ви починаєте готувати {$result}.
food-prep-missing = Частина інгредієнтів зникла.
food-prep-done = Ви приготували {THE($result)}.

## Кухонне приладдя
cooking-appliance-full = {CAPITALIZE(THE($appliance))} — усередині вже немає місця.
cooking-appliance-turn-on = Увімкнути
cooking-appliance-turn-off = Вимкнути
cooking-appliance-eject = Вийняти все
cooking-appliance-examine-on = Стан: [color=green]увімкнено[/color].
cooking-appliance-examine-off = Стан: [color=gray]вимкнено[/color].
cooking-appliance-examine-contents = Усередині {$count ->
    [one] [color=yellow]1[/color] предмет
   *[other] предметів: [color=yellow]{$count}[/color]
}.
cooking-progress-examine = Готовність приблизно [color=yellow]{$percent}%[/color] ({$method}).
cooking-progress-burning = Страва починає [color=red]підгоряти[/color]!

## Способи приготування
cooking-method-assemble = Обробна дошка
cooking-method-microwave = Мікрохвильова піч
cooking-method-oven = Духовка
cooking-method-griddle = Смажильна поверхня або гриль
cooking-method-fry = Фритюрниця
cooking-method-pot = Каструля для супу
cooking-method-process = Кухонний комбайн
cooking-method-roll = Качалка
cooking-method-dry = Сушарка
cooking-verb-assemble = складання
cooking-verb-microwave = приготування в мікрохвильовці
cooking-verb-oven = випікання
cooking-verb-griddle = обсмажування
cooking-verb-fry = смаження у фритюрі
cooking-verb-pot = варіння
cooking-verb-process = обробка в комбайні
cooking-verb-roll = розкачування
cooking-verb-dry = сушіння
cooking-tag-meat = будь-яке м’ясо

## Групи
cooking-group-pizza = Піца
cooking-group-savory = Несолодкі страви
cooking-group-breads = Хліб
cooking-group-breakfast = Сніданки
cooking-group-moth = Кухня ніан
cooking-group-pasta = Паста
cooking-group-dessert = Десерти
cooking-group-soup = Супи
cooking-group-pie = Пироги
cooking-group-bars-and-cookies = Батончики й печиво
cooking-group-cake = Торти
cooking-group-salad = Салати
cooking-group-other = Інше
cooking-group-medicinal = Лікувальні страви
cooking-group-secret = Таємні рецепти
cooking-group-basics = Основи
cooking-group-burgers = Бургери
cooking-group-sandwiches = Сендвічі
cooking-group-pastries = Випічка
cooking-group-frozen = Заморожені ласощі
cooking-group-mexican = Мексиканська кухня
cooking-group-lizard = Тізірська кухня
cooking-group-martian = Марсіанська кухня

## Якість
food-quality-examine = На вигляд ця страва [color=yellow]{$quality ->
    [1] непогана
    [2] добра
    [3] дуже добра
    [4] чудова
   *[5] справжній шедевр
}[/color]. На того, хто скуштує її першим, чекає приємний сюрприз.
food-quality-examine-bitten = На вигляд ця страва [color=yellow]{$quality ->
    [1] непогана
    [2] добра
    [3] дуже добра
    [4] чудова
   *[5] справжній шедевр
}[/color], але хтось уже відкусив шматочок.

## Фритюрниця
deep-fryer-examine-oil = У чані [color=yellow]{$amount} од.[/color] олії.
deep-fryer-examine-low-oil = У чані [color=red]{$amount} од.[/color] олії. Для роботи потрібно щонайменше {$minimum} од.
deep-fried-name-1 = {$baseName} у легкій засмажці
deep-fried-name-2 = {$baseName} із золотавою скоринкою
deep-fried-name-3 = {$baseName} у фритюрі
deep-fried-examine-1 = Цю страву ненадовго занурили в гарячу олію.
deep-fried-examine-2 = Золотава й хрумка скоринка.
deep-fried-examine-3 = Страву засмажили до темно-коричневої скоринки.
grilled-food-name-1 = {$name} з гриля легкої просмажки
grilled-food-name-2 = {$name} на грилі
grilled-food-name-3 = {$name} з гриля сильної просмажки
grilled-food-name-4 = {$name} з гриля неймовірної просмажки
grilled-food-desc-1 = {$desc} Злегка підсмажено на грилі.
grilled-food-desc-2 = {$desc} Приготовано на грилі.
grilled-food-desc-3 = {$desc} Добряче просмажено на грилі.
grilled-food-desc-4 = {$name} з гриля неймовірної просмажки. Нагадує вашу дружину… Хоча зачекайте, це ж набагато гарніше!

## Паливо
cooking-fuel-full = {CAPITALIZE(THE($appliance))} більше не вмістить палива.
cooking-fuel-added = Ви додаєте {THE($fuel)} у {THE($appliance)}.
cooking-fuel-examine = Палива вистачить приблизно на [color=yellow]{$seconds}[/color] с.

## Каструля для супу
cooking-pot-added = Ви кидаєте {THE($item)} у {THE($pot)}.
cooking-pot-custom = Звідти, де стоїть {THE($pot)}, тхне чимось огидним.
metamorphic-name-bowl = миска з вмістом «{$reagent}»
cooking-pot-eject = Вийняти інгредієнти
cooking-pot-examine-header = Усередині є такі інгредієнти:
cooking-pot-examine-item = - {$item}
cooking-pot-cooked = {CAPITALIZE(THE($pot))} булькає, поки інгредієнти уварюються.

## Автомати для приготування страв
food-dispenser-make = Приготувати {$item}
food-dispenser-selected = Тепер автомат видає {$item}.
food-dispenser-missing = Для цього бракує інгредієнтів.
food-dispenser-none-selected = Спершу виберіть, що має видавати автомат.
food-dispenser-cannot-add = Це не можна додати на {THE($target)}.
food-dispenser-examine = Для видачі вибрано [color=yellow]{$item}[/color].
food-dispenser-none = нічого
food-sequence-ice-cream-gen = {$content} морозиво
food-sequence-ice-cream-separator = {" "}і{" "}
food-sequence-content-ice-cream-vanilla = ванільне
food-sequence-content-ice-cream-chocolate = шоколадне
food-sequence-content-ice-cream-berry = ягідне
food-sequence-content-ice-cream-lemon = лимонне
food-sequence-content-ice-cream-banana = бананове
food-sequence-content-ice-cream-cherry = вишневе
food-sequence-content-ice-cream-orange = апельсинове

## Кавоварка
coffeemaker-brew = Заварити
coffeemaker-take = Взяти {$item}
coffeemaker-busy = Кава вже заварюється.
coffeemaker-unpowered = Немає живлення.
coffeemaker-no-cartridge = У кавоварці немає кавового картриджа.
coffeemaker-cartridge-empty = Картридж порожній.
coffeemaker-no-pot = У кавоварці немає кавника.
coffeemaker-pot-full = Кавник уже повний.
coffeemaker-stock-full = Більше сюди не вміститься.
coffeemaker-examine-cartridge = У картриджі залишилося заварювань: [color=yellow]{$charges}[/color].
coffeemaker-examine-stock = У запасі: [color=yellow]{$count}[/color] × {$item}.
coffeemaker-slot-pot = Кавник
coffeemaker-slot-cartridge = Картридж
coffee-cartridge-examine = Залишилося заварювань: [color=yellow]{$charges}[/color].

## Довідник
guidebook-meal-ingredients-header = Інгредієнти
guidebook-meal-tools-header = Інструменти
guidebook-meal-products-header = На виході
guidebook-meal-result-count = {$name} × {$count}
guidebook-meal-method = [bold]{$method}[/bold], {$seconds} с
guidebook-meal-temperature = за температури від {$temperature} К
guidebook-meal-solid = [bold]{$ingredient}[/bold]
guidebook-meal-count = × {$amount}
guidebook-meal-tag = [bold]{$tag}[/bold]
guidebook-meal-group = [bold]будь-що з групи «{$group}»[/bold]
guidebook-meal-reagent-color = [color={$color}]■[/color]
guidebook-meal-reagent = [bold]{$reagent}[/bold]
guidebook-meal-reagent-amount = × {$amount} од.
guidebook-meal-quality = Якість — [color=yellow]{$stars}[/color]
guidebook-meal-buff = Бонус — {$buff}
guidebook-meal-source-link = [textlink="(рецепт)" link="{$guide}"]
guidebook-meal-used-in = Входить до складу таких страв — {$recipes}
guidebook-meal-used-in-link = [textlink="{$name}" link="{$guide}"]
guide-entry-cooking = Кулінарія
guide-entry-cooking-basics-recipes = Основи
guide-entry-burger-recipes = Бургери
guide-entry-sandwich-recipes = Сендвічі
guide-entry-pastry-recipes = Випічка
guide-entry-frozen-recipes = Заморожені ласощі
guide-entry-mexican-recipes = Мексиканська кухня
guide-entry-lizard-recipes = Тізірська кухня
guide-entry-martian-recipes = Марсіанська кухня

## Сповіщення
alerts-food-haste-name = Ситість
alerts-food-haste-desc = Після такої трапези ви аж підстрибуєте від бадьорості. Ви рухаєтеся й працюєте трохи швидше.
alerts-food-chill-name = Прохолода
alerts-food-chill-desc = Ніщо не зрівняється з морозивом у спеку. Ваше тіло довше зберігає прохолоду.
alerts-food-grounded-name = Заземлення
alerts-food-grounded-desc = Після цієї страви ви почуваєтеся надпровідником. Електричний струм оминає вас.
alerts-food-mute-name = Мову відібрало
alerts-food-mute-desc = ...
alerts-food-waddle-name = Хода перевальцем
alerts-food-waddle-desc = Після цієї страви так і кортить попустувати.
alerts-food-ashstorm-name = Захист від попільних бур
alerts-food-ashstorm-desc = Після цієї страви ви почуваєтеся так, ніби народилися на Лаваленді. Попільні бурі вам не страшні.
alerts-food-italian-name = Обійми лінгвіні
alerts-food-italian-desc = Вам раптом страшенно захотілося розмахувати руками під час розмови.
alerts-food-french-name = Паризький шик
alerts-food-french-desc = Раптом здається, що будь-яка дрібниця варта палкої дискусії.

## Реагенти
reagent-name-soup-tomato = томатний суп
reagent-desc-soup-tomato = Теплий, червоний і по-домашньому затишний.
reagent-name-love = любов
reagent-desc-love = Таємний інгредієнт.
reagent-love-effect-1 = Ви відчуваєте, що вас люблять.
reagent-love-effect-2 = Хтось вклав у цю страву всю душу.
flavor-complex-love = наче приготовано з любов’ю

## Поцілунок шеф-кухаря
chef-kiss-verb = Подарувати поцілунок шеф-кухаря
chef-kiss-self = Ви даруєте {THE($food)} фірмовий поцілунок шеф-кухаря.
chef-kiss-others = {CAPITALIZE(THE($user))} дарує {THE($food)} фірмовий поцілунок шеф-кухаря.
chef-kiss-examine = Поцілунок шеф-кухаря надав би страві «{THE($food)}» особливого смаку.
plate-slot-food = Їжа

## Реагенти для приготування страв
reagent-name-sprinkles = кондитерська посипка
reagent-desc-sprinkles = Барвисті крупинки цукру для оздоблення солодощів.
reagent-name-caramel = карамель
reagent-desc-caramel = Цукор, який нагрівали, поки він не став золотавим і липким.
reagent-name-peanut-butter = арахісова паста
reagent-desc-peanut-butter = Густа горіхова намазка.
reagent-name-vanilla = ваніль
reagent-desc-vanilla = Солодкий, запашний екстракт ванілі.
reagent-name-cherry-jelly = вишневе желе
reagent-desc-cherry-jelly = Солодке желе з вишень.
reagent-name-blue-cherry-jelly = желе із синіх вишень
reagent-desc-blue-cherry-jelly = Солодке желе із синіх вишень.
reagent-name-honey = мед
reagent-desc-honey = Солодкий, липкий і золотавий.
reagent-name-korta-flour = борошно з горіхів корта
reagent-desc-korta-flour = Борошно грубого помелу з горіхів корта. Один з основних продуктів харчування унаті.
reagent-name-korta-nectar = нектар корта
reagent-desc-korta-nectar = Солодкий нектар, вичавлений з горіхів корта.
reagent-name-korta-milk = молоко з горіхів корта
reagent-desc-korta-milk = Молоко з виразним горіховим смаком, приготоване з корта.
reagent-name-char = обвуглені крихти
reagent-desc-char = Підгорілі шматочки з гриля з ароматом диму.
reagent-name-martian-batter = марсіанський кляр
reagent-desc-martian-batter = Рідке тісто для страв марсіанської кухні.
reagent-name-juice-blumpkin = сік синього гарбуза
reagent-desc-juice-blumpkin = Густий синій сік із синього гарбуза. На смак жахливий.
reagent-name-yoghurt = йогурт
reagent-desc-yoghurt = Густі заквашені вершки з кислинкою.
reagent-name-worcestershire = вустерський соус
reagent-desc-worcestershire = Пікантний ферментований соус.
reagent-name-pancake-batter = тісто для млинців
reagent-desc-pancake-batter = Рідке тісто для випікання млинців.
reagent-name-red-bay = приправа «Червона затока»
reagent-desc-red-bay = Гостра суміш приправ.
reagent-name-gravy = підлива
reagent-desc-gravy = Насичений коричневий соус, яким поливають страви.
reagent-name-dashi = дасі
reagent-desc-dashi = Легкий бульйон, що слугує основою для багатьох супів.
reagent-name-cornmeal-batter = кукурудзяне тісто
reagent-desc-cornmeal-batter = Рідке тісто для кукурудзяного хліба.
reagent-name-laugh-syrup = сироп сміху
reagent-desc-laugh-syrup = Солодкий сироп, вичавлений зі сміхотливого гороху.
reagent-name-teriyaki = соус теріякі
reagent-desc-teriyaki = Солодко-солона глазур.
reagent-name-curry-powder = порошок карі
reagent-desc-curry-powder = Запашна суміш мелених прянощів, що зігріває.
reagent-name-corn-starch = кукурудзяний крохмаль
reagent-desc-corn-starch = Дрібний білий порошок із кукурудзи.
reagent-name-curry-sauce = соус карі
reagent-desc-curry-sauce = Пряний соус для приготування карі.
reagent-name-chocolate-pudding = шоколадний пудинг
reagent-desc-chocolate-pudding = Ніжний пудинг із насиченим смаком шоколаду.
reagent-name-vanilla-pudding = ванільний пудинг
reagent-desc-vanilla-pudding = Ніжний пудинг зі смаком ванілі.
reagent-name-rice-flour = рисове борошно
reagent-desc-rice-flour = Борошно зі змеленого рису.
reagent-name-olive-paste = оливкова паста
reagent-desc-olive-paste = Подрібнені оливки. Додайте води й відтисніть, щоб отримати оливкову олію.
reagent-name-coconut-milk = кокосове молоко
reagent-desc-coconut-milk = Густе, наче вершки, молоко, вичавлене з кокосів.
reagent-name-juice-peach = персиковий сік
reagent-desc-juice-peach = Солодкий сік із персиків.
reagent-name-menthol = ментол
reagent-desc-menthol = Екстракт м’яти, що дарує відчуття прохолоди.
reagent-name-mint-extract = екстракт м’яти
reagent-desc-mint-extract = Концентрований м’ятний ароматизатор.
reagent-name-liquid-gibs = рідкі тельбухи
reagent-desc-liquid-gibs = Перемелене м’ясо. Краще не розпитуйте.
reagent-name-pickle-juice = огірковий розсіл
reagent-desc-pickle-juice = Солоний розсіл із кислинкою.
reagent-name-whipped-cream = збиті вершки
reagent-desc-whipped-cream = Легкі та пухкі збиті вершки.
reagent-name-corn-syrup = кукурудзяний сироп
reagent-desc-corn-syrup = Дуже солодкий сироп із кукурудзяного крохмалю.
reagent-name-liquid-electricity = рідка електрика
reagent-desc-liquid-electricity = Потріскує в склянці.
flavor-complex-caramel = як карамель
flavor-complex-vanilla = як ваніль
flavor-complex-coconut = як кокос
flavor-complex-peach = як персики
flavor-complex-pickle = як солоні огірки

## Страви за власним рецептом
food-sequence-custom-separator = ,{" "}
food-sequence-custom-sandwich-gen = сендвіч із начинкою «{$content}»
food-sequence-custom-pizza-gen = піца з начинкою «{$content}»
food-sequence-custom-pasta-gen = паста з додатками «{$content}»
food-sequence-custom-salad-gen = салат із суміші «{$content}»
food-sequence-custom-pie-gen = пиріг із начинкою «{$content}»
