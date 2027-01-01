heart-rate-racing = Ваше серце шалено калатає!
heart-rate-calmed = { CAPITALIZE(POSS-ADJ($target)) } серцебиття вирівнюється.
cardiac-arrest-self = У грудях стискає, і ваше серце зупиняється!
cardiac-arrest-restarted = { CAPITALIZE(POSS-ADJ($target)) } серце знову б’ється!
cardiac-arrest-shock-failed = { CAPITALIZE(POSS-ADJ($target)) } серце не реагує на розряд.
cardiac-arrest-caused = { CAPITALIZE(POSS-ADJ($target)) } серце зупиняється!
defibrillator-too-weak = Розряд надто слабкий, щоб реанімувати пацієнта.
heart-rhythm-steady = Ритм рівний
heart-rhythm-racing = Серцебиття надто швидке
heart-rhythm-stopped = Серцебиття немає
brain-oxygen-blue-lips = [color=#6f8fd6]{ CAPITALIZE(POSS-ADJ($target)) } губи посиніли.[/color]
drag-bleed-puller = Ви тягнете { THE($target) }, і позаду залишається кривавий слід!
drag-bleed-crawling = Коли ви повзете, ваші рани розриваються!
alerts-racing-heart-name = Надто швидке серцебиття
alerts-racing-heart-desc = Ваше серце б’ється небезпечно швидко. Якщо ритм невдовзі не сповільниться, серце зупиниться.
alerts-weak-heart-name = Ослаблене серце
alerts-weak-heart-desc = Ваше серце ще відновлюється. Відпочиньте в ліжку й не бігайте, інакше воно може знову зупинитися.
alerts-cardiac-arrest-name = Зупинка серця
alerts-cardiac-arrest-desc = Ваше серце зупинилося. Вам негайно потрібен дефібрилятор.
manual-defibrillator-title = Дефібрилятор
manual-defibrillator-low = Слабкий
manual-defibrillator-standard = Звичний
manual-defibrillator-high = Сильний
manual-defibrillator-no-patient = Немає пацієнта
manual-defibrillator-no-rate = -- уд./хв
manual-defibrillator-rate = { $rate } уд./хв
life-support-connected = Ви під’єднуєте { THE($target) } до апарата життєзабезпечення.
weak-heart-strained = У грудях болить. Сповільніться!
weak-heart-recovered = Ви відчуваєте, що серце знову набралося сил.
entity-effect-guidebook-restart-heart = { $chance ->
        [1] Дає
       *[other] З імовірністю { NATURALPERCENT($chance, 2) } дає
    } шанс відновити серцебиття після зупинки серця з імовірністю { NATURALPERCENT($restart, 2) }
entity-effect-guidebook-raise-heart-rate = { $chance ->
        [1] Прискорює
       *[other] З імовірністю { NATURALPERCENT($chance, 2) } прискорює
    } серцебиття{ $dangerous ->
        [true] { " " }до небезпечного рівня
       *[false] { "" }
    }
entity-effect-guidebook-lower-heart-rate = { $chance ->
        [1] Сповільнює
       *[other] З імовірністю { NATURALPERCENT($chance, 2) } сповільнює
    } серцебиття
entity-effect-guidebook-adjust-concussion = { $chance ->
        [1] { $heals ->
            [true] Полегшує
           *[false] Посилює
        }
       *[other] З імовірністю { NATURALPERCENT($chance, 2) } { $heals ->
            [true] полегшує
           *[false] посилює
        }
    } симптоми струсу мозку