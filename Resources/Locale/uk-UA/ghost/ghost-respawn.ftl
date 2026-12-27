ghost-respawn-time-left = Перед респавном потрібно зачекати { $time } 
    { $time ->
        [one] хв
       *[other] хв
    }
ghost-respawn-max-players = Функція недоступна: на сервері має бути менше ніж { $players } гравців.
ghost-respawn-window-title = Правила повернення до раунду
ghost-respawn-window-rules-footer = Використовуючи цю функцію, ви [color=#ff7700]погоджуєтеся[/color] [color=#ff0000]не переносити[/color] знання попереднього персонажа на нового. За порушення цього правила [color=#ff0000]можна отримати бан на термін від одного дня[/color].
ghost-respawn-same-character = Ви не можете приєднатися до раунду тим самим персонажем. Змініть персонажа в меню налаштувань.
ghost-respawn-log-character-almost-same = Гравець { $player } { $try ->
    [true] приєднався
    *[false] спробував приєднатися
} у раунд після респауну зі схожим іменем. Минуле ім'я: { $oldName }, поточне: { $newName }.
ghost-respawn-log-return-to-lobby = { $userName } повернувся до лобі.
ghost-respawn-minutes-left = Респавн: {$time} хв
ghost-respawn-seconds-left = Респавн: {$time} с