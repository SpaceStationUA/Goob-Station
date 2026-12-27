defusable-examine-defused = {CAPITALIZE(THE($name))} є [color=lime]знешкодженим[/color].
defusable-examine-live = {CAPITALIZE(THE($name))} [color=red]цокає[/color]. Залишилося [color=red]{$time}[/color] с.
defusable-examine-live-display-off = {CAPITALIZE(THE($name))} [color=red]цокає[/color], але таймер, схоже, вимкнений.
defusable-examine-inactive = {CAPITALIZE(THE($name))} є [color=lime]неактивним[/color], але все ще може бути увімкненим.
defusable-examine-bolts = Болти {$down ->
[true] [color=red]вниз[/color]
*[false] [color=green]вгору[/color]
}.