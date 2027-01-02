
# Pirate: a zero delay has its own wording
timer-trigger-verb-set = { $time ->
        [0] Без затримки
       *[other] {$time} секунд
    }
timer-trigger-verb-set-current = { $time ->
        [0] Без затримки (поточний)
       *[other] {$time} секунд (поточний)
    }
timer-trigger-verb-cycle = Циклічна затримка
timer-trigger-examine = { $time ->
        [0] Таймер вимкнено: спрацює одразу після активації.
       *[other] Таймер встановлено на {$time} секунд.
    }
timer-trigger-popup-set = { $time ->
        [0] Таймер вимкнено: спрацює одразу після активації!
       *[other] Таймер встановлено на {$time} секунд.
    }
timer-trigger-activated = Ви активували {THE($device)}.