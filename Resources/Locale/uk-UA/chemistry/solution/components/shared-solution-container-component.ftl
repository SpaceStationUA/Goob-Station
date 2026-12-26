shared-solution-container-component-on-examine-empty-container = Не містить хімічних речовин.
shared-solution-container-component-on-examine-main-text = Вміст: { $chemCount ->
    [1] одна речовина
   *[other] суміш речовин
    }. Опис: [color={$color}]{$desc}[/color].
shared-solution-container-component-on-examine-worded-amount-one-reagent = хімічну речовину.
shared-solution-container-component-on-examine-worded-amount-multiple-reagents = суміш хімічних речовин.
examinable-solution-has-recognizable-chemicals = Розпізнані речовини: {$recognizedString}.
examinable-solution-recognized-first = [color={$color}]{$chemical}[/color]
examinable-solution-recognized-next = , [color={$color}]{$chemical}[/color]
examinable-solution-recognized-last = та [color={$color}]{$chemical}[/color]
examinable-solution-recognized = [color={$color}]{$chemical}[/color]
examinable-solution-on-examine-volume = { $fillLevel ->
    [exact] Об'єм розчину: [color=white]{$current}/{$max}u[/color].
   *[other] [bold]{ $fillLevel ->
        [full] [color=white]Заповнено вщерть[/color]
        [mostlyfull] [color=#DFDFDF]Майже повністю заповнено[/color]
        [halffull] [color=#C8C8C8]Наполовину заповнено[/color]
        [halfempty] [color=#C8C8C8]Наполовину порожньо[/color]
        [mostlyempty] [color=#A4A4A4]Майже порожньо[/color]
       *[empty] [color=gray]Порожньо[/color]
    }[/bold].
    }
examinable-solution-on-examine-volume-no-max = { $fillLevel ->
    [exact] Об'єм розчину: [color=white]{$current}u[/color].
   *[other] [bold]{ $fillLevel ->
        [full] [color=white]Заповнено вщерть[/color]
        [mostlyfull] [color=#DFDFDF]Майже повністю заповнено[/color]
        [halffull] [color=#C8C8C8]Наполовину заповнено[/color]
        [halfempty] [color=#C8C8C8]Наполовину порожньо[/color]
        [mostlyempty] [color=#A4A4A4]Майже порожньо[/color]
       *[empty] [color=gray]Порожньо[/color]
    }[/bold].
    }
examinable-solution-on-examine-volume-puddle = Калюжа { $fillLevel ->
    [exact] [color=white]{$current}u[/color].
    [full] величезна та переливається!
    [mostlyfull] величезна та переливається!
    [halffull] глибока та тече.
    [halfempty] дуже глибока.
   *[mostlyempty] збирається докупи.
    [empty] утворює кілька малих калюж.
    }
-solution-vague-fill-level = { $fillLevel ->
        [full] [color=white]Повне[/color]
        [mostlyfull] [color=#DFDFDF]Майже повне[/color]
        [halffull] [color=#C8C8C8]Наполовину повне[/color]
        [halfempty] [color=#C8C8C8]Наполовину порожнє[/color]
        [mostlyempty] [color=#A4A4A4]Майже порожнє[/color]
       *[empty] [color=gray]Порожнє[/color]
    }