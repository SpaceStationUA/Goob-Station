alerts-pirate-bathroom-name = Туалет
alerts-pirate-bathroom-desc = Ліва смужка показує, як сильно хочеться по-маленькому, а права — по-великому. Червона означає, що терпіти вже важко.
alerts-pirate-bathroom-levels = По-маленькому: [color=#e6d24a]{ $bladder }%[/color]
    По-великому: [color=#b5763c]{ $bowel }%[/color]

bathroom-verb-bladder = Сходити по-маленькому
bathroom-verb-bowel = Сходити по-великому
bathroom-verb-flush = Змити
bathroom-verb-take-dung = Забрати на добриво
bathroom-verb-sample = Здати аналіз сечі
bathroom-verb-not-needed = Зараз не хочеться.
bathroom-verb-need-sitting = Спершу сядьте на унітаз.
bathroom-verb-occupied = Унітаз зайнятий.
bathroom-verb-clogged = Унітаз забитий. Потрібен вантуз.

bathroom-urge-bladder = Хочеться в туалет по-маленькому.
bathroom-urge-bowel = Хочеться в туалет по-великому.
bathroom-strong-bladder = Ви ледве терпите! Треба в туалет!
bathroom-strong-bowel = У животі бурчить! Треба в туалет!
bathroom-relieved = Яке полегшення!
bathroom-accident-bladder = Ви не втерпіли й намочили штани!
bathroom-accident-bladder-others = { $user } не { GENDER($user) ->
        [male] втерпів
        [female] втерпіла
        [neuter] втерпіло
       *[other] втерпіли
    }, і на підлозі з'являється калюжа!
bathroom-accident-bowel = Ви не втерпіли...
bathroom-accident-bowel-others = { $user } не { GENDER($user) ->
        [male] втерпів
        [female] втерпіла
        [neuter] втерпіло
       *[other] втерпіли
    }... Краще відійти.
bathroom-fright = Від переляку ви намочили штани!
bathroom-drunk-bladder = Ви такі п'яні, що й не помітили, як намочили штани!
bathroom-drunk-bowel = Ви такі п'яні, що й не помітили, як випорожнилися просто на місці...

bathroom-toilet-clogged = Унітаз забився!
bathroom-toilet-unclogged = Ви прочистили унітаз.
bathroom-toilet-examine-unflushed = [color=yellow]Хтось не змив за собою.[/color]
bathroom-toilet-examine-clogged = [color=orange]Унітаз забитий. Допоможе вантуз.[/color]

reagent-name-pirate-urine = сеча
reagent-desc-pirate-urine = У ній лишаються сліди речовин, які були в крові. Щоб їх побачити, поставте зразок у хім-майстер.
reagent-name-pirate-laxative = проносне
reagent-desc-pirate-laxative = Сульфат натрію. Десять одиниць змусять шукати туалет, а п'ятнадцяти вистачить, щоб до нього не добігти.

entity-effect-guidebook-adjust-bathroom-need = { $chance ->
        [1] Викликає
       *[other] Може викликати
    } { $need ->
        [bladder] потребу сходити по-маленькому
       *[other] потребу сходити по-великому
    }

ent-PirateDung = купка
    .desc = Хтось не добіг до туалету. Ботаніки знайдуть їй застосування.
