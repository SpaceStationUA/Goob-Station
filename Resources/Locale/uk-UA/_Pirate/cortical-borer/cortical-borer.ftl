## Зараження

entity-effect-status-effect-CorticalBorerProtection = захист від кортикального бурильника
cortical-borer-has-host = У вас уже є носій.
cortical-borer-host-already-infested = {$target} уже заражений кортикальним бурильником.
cortical-borer-invalid-host = {$target} не підходить як носій.
cortical-borer-face-covered = Обличчя {$target} закрите.
cortical-borer-headless = У {$target} немає голови!
cortical-borer-start-infest = Ви починаєте заповзати в {$target}.

## Загальні повідомлення
cortical-borer-no-host = У вас немає носія.
cortical-borer-dead-host = Ваш носій мертвий.
cortical-borer-not-enough-chem = У вас недостатньо хімікатів.
cortical-borer-not-enough-chem-storage = Ви не можете накопичити стільки хімікатів.
cortical-borer-sugar-block = Ви відчуваєте солодкий присмак.

## Контроль
cortical-borer-already-control = Ви вже контролюєте свого носія.
cortical-borer-vomit = {$name} вибльовує {$egg}!

## Інтерфейс
cortical-borer-dispenser-window-cost = {$cost} хімікатів

## Роль привида
cortical-borer-ghostrole-name = Кортикальний бурильник
cortical-borer-ghostrole-desc = Космічний паразит, що проникає в голови живих істот, керує їхніми тілами та відкладає яйця.
cortical-borer-ghostrole-rules = Поширюйте свій вулик і відкладайте яйця. Безпідставні вбивства не є вашою метою: не вбивайте без вагомої причини та дотримуйтеся правил сервера для антагоністів.

## Огляд
infested-control-examined = Ви контролюватимете це тіло ще [color=#d842fc]{$timeremaining}[/color] с.
cortical-borer-self-examine = У вас [color=#d842fc]{$chempoints}[/color] хімікатів.

## Сповіщення та канали
alerts-borer-chemical-name = Хімікати
alerts-borer-chemical-desc = Хімікати, які виробляє ваше тіло і які витрачаються під час використання здібностей.
collective-mind-borer = Колективний розум бурильників
chat-radio-cortical-borer = Колективний розум бурильників

## Довідник і хірургія
guide-entry-cortical-borer = Кортикальний бурильник
surgery-popup-step-SurgeryStepRemoveCorticalBorer = {$user} видаляє кортикального бурильника з {$part} у {$target}!

## Сутності
ent-MobCorticalBorer = кортикальний бурильник
    .desc = Паразитичний черв, що проникає в мозок носія та відкладає яйця.
ent-CorticalBorerEgg = яйце кортикального бурильника
    .desc = Воно тривожно вологе й м'яке.
ent-MindRoleCorticalBorer = роль кортикального бурильника
    .desc = { ent-BaseMindRole.desc }
ent-ActionCorticalBorerChemMenu = Хімікати
    .desc = Відкрити меню хімікатів для введення реагентів носієві.
ent-ActionCorticalBorerInfest = Заразити
    .desc = Проникнути в гуманоїда з кровоносною системою.
ent-ActionCorticalBorerEject = Покинути носія
    .desc = Вибратися з тіла поточного носія.
ent-ActionCheckBlood = Перевірити кров
    .desc = Дослідити кров і стан свого носія.
ent-ActionControlHost = Перехопити контроль
    .desc = Повністю контролювати притомного носія протягом 40 секунд.
ent-ActionEndControlHost = Відмовитися від контролю
    .desc = Достроково повернути носієві контроль над тілом.
ent-ActionLayEggHost = Відкласти яйце
    .desc = Змусити носія виблювати яйце. Витрачає 200 хімікатів.
ent-SurgeryCorticalBorerRemoval = Видалення кортикального бурильника
    .desc = Хірургічне видалення кортикального бурильника з тіла.
ent-SurgeryStepRemoveCorticalBorer = Видалити кортикального бурильника
    .desc = Обережно витягнути паразита з мозку.
