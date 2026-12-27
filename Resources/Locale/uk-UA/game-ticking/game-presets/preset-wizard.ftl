## Survivor

roles-antag-survivor-name = Вцілілий
roles-antag-survivor-objective = Поточна ціль: вижити
survivor-role-greeting = Ви — вцілілий. Ваше головне завдання — повернутися живим до Центрального Командування.
    Запасіться зброєю та боєприпасами, щоб вижити.
    Не довіряйте нікому.
survivor-round-end-dead-count = {
    $deadCount ->
        [one] [color=red]{$deadCount}[/color] вцілілий загинув.
        [few] [color=red]{$deadCount}[/color] вцілілі загинули.
        *[other] [color=red]{$deadCount}[/color] вцілілих загинуло.
}
survivor-round-end-alive-count = {
    $aliveCount ->
        [one] [color=yellow]{$aliveCount}[/color] вцілілий залишився на станції.
        [few] [color=yellow]{$aliveCount}[/color] вцілілі залишилися на станції.
        *[other] [color=yellow]{$aliveCount}[/color] вцілілих залишилося на станції.
}
survivor-round-end-alive-on-shuttle-count = {
    $aliveCount ->
        [one] [color=green]{$aliveCount}[/color] вцілілий евакуювався.
        [few] [color=green]{$aliveCount}[/color] вцілілі евакуювалися.
        *[other] [color=green]{$aliveCount}[/color] вцілілих евакуювалося.
}