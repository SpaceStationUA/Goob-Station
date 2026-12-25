game-ticker-restart-round = Перезапуск...
game-ticker-start-round = Раунд почнеться зараз...
game-ticker-start-round-cannot-start-game-mode-fallback = Неможливо почати режим {$failedGameMode}! Повернення до {$fallbackMode}...
game-ticker-start-round-cannot-start-game-mode-restart = Неможливо почати режим {$failedGameMode}! Перезапуск...
game-ticker-start-round-invalid-map = Вибрана мапа {$map} не підходить для ігрового режиму {$mode}. Режим може не працювати належним чином...
game-ticker-unknown-role = Невідомий
game-ticker-delay-start = Початок раунду відкладено на {$seconds} секунд.
game-ticker-pause-start = Початок раунду призупинено.
game-ticker-pause-start-resumed = Відлік до початку раунду відновлено.
game-ticker-player-join-game-message = Вітаємо на станції 14! Якщо ви граєте вперше, обов’язково прочитайте правила гри та не бійтеся просити допомоги в LOOC (локальний OOC) або OOC (зазвичай доступний лише між раундами).
game-ticker-get-info-text = Привіт і вітаємо на [color=white]Космічній Станції 14![/color]
                            Номер раунду: [color=white]#{$roundId}[/color]
                            Кількість гравців: [color=white]{$playerCount}[/color]
                            Мапа: [color=white]{$mapName}[/color]
                            Режим: [color=white]{$gmTitle}[/color]
                            >[color=yellow]{$desc}[/color]
game-ticker-get-info-preround-text = Привіт і вітаємо на [color=white]Космічній Станції 14![/color]
                            Номер раунду: [color=white]#{$roundId}[/color]
                            Кількість гравців: [color=white]{$playerCount}[/color] ([color=white]{$readyCount}[/color] {$readyCount ->
                                [one] готовий
                                *[other] готових
                            })
                            Мапа: [color=white]{$mapName}[/color]
                            Режим: [color=white]{$gmTitle}[/color]
                            >[color=yellow]{$desc}[/color]
game-ticker-no-map-selected = [color=yellow]Мапа не обрана![/color]
game-ticker-player-no-jobs-available-when-joining = Під час спроби приєднатися до гри не було доступних професій.
game-ticker-player-no-spawn-point = На обраній станції немає доступного місця для появи. Повідомте адміністрацію через AHelp.

# Displayed in chat to admins when a player joins
player-join-message = Гравець {$name} приєднався!
player-first-join-message = Гравець {$name} приєднався ВПЕРШЕ.

# Displayed in chat to admins when a player leaves
player-leave-message = Гравець {$name} вийшов!
latejoin-arrival-announcement = {$character} ({$job}) прибув на станцію!
latejoin-arrival-sender = Станція
latejoin-arrivals-direction = Трансфер до вашої станції прибуде незабаром.
latejoin-arrivals-direction-time = Шатл, який доправить вас на станцію, прибуде через {$time}.
preset-not-enough-ready-players = Не вдається запустити {$presetName}. Потрібно {$minimumPlayers} гравців, але у нас є {$readyPlayersCount}.
preset-no-one-ready = Не вдається запустити {$presetName}. Жоден гравець не готовий.
game-ticker-welcome-to-the-station = Ласкаво просимо до команди станції, приємного перебування!

# Відображається в чаті адміністраторам, коли гравець приєднується
latejoin-arrivals-dumped-from-shuttle = Таємнича сила заважає вам вилетіти з шатлом прибуття.
latejoin-arrivals-teleport-to-spawn = Таємнича сила телепортує вас з шатла прибуття. Вдалої зміни!
latejoin-arrival-announcement-special = {$job} {$character} на борту!
game-run-level-PreRoundLobby = Лобі перед раундом
game-run-level-InRound = У раунді
game-run-level-PostRound = Після раунду