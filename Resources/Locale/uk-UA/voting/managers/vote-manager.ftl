# Displayed as initiator of vote when no user creates the vote
ui-vote-initiator-server = Сервер

## Default.Votes
ui-vote-restart-title = Перезапуск раунду
ui-vote-restart-succeeded = Голосування за перезапуск успішне.
ui-vote-restart-failed = Голосування за перезапуск не пройшло (потрібно { TOSTRING($ratio, "P0") }).
ui-vote-restart-fail-not-enough-ghost-players = Голосування за перезапуск неможливе: для його початку потрібно щонайменше { $ghostPlayerRequirement }% гравців-привидів. Наразі їх недостатньо.
ui-vote-restart-yes = Так
ui-vote-restart-no = Ні
ui-vote-restart-abstain = Утриматися
ui-vote-restart-fail-min-round-duration = Голосування за перезапуск неможливе: поточний раунд триває менше ніж { $minRoundDuration } хв. Зачекайте трохи.
ui-vote-gamemode-title = Наступний ігровий режим
ui-vote-gamemode-tie = Нічия у голосуванні! Вибираємо... { $picked }
ui-vote-gamemode-win = Переміг режим { $winner }!
ui-vote-map-title = Наступна мапа
ui-vote-map-tie = Нічия у голосуванні! Вибираємо... { $picked }
ui-vote-map-win = Перемогла мапа { $winner }!
ui-vote-map-notlobby = Голосування за мапу можливе лише в лобі до початку раунду!
ui-vote-map-notlobby-time = Голосування за мапу можливе лише в лобі, коли до початку раунду залишилося щонайменше { $time }!
ui-vote-votekick-unknown-initiator = Гравець
ui-vote-votekick-unknown-target = Невідомий гравець
ui-vote-votekick-title = { $initiator } розпочав голосування за виключення користувача: { $targetEntity }. Причина: { $reason }
ui-vote-votekick-yes = Так
ui-vote-votekick-no = Ні
ui-vote-votekick-abstain = Утриматися
ui-vote-votekick-success = Голосування за виключення { $target } успішне. Причина: { $reason }
ui-vote-votekick-failure = Голосування за виключення { $target } провалено. Причина: { $reason }
ui-vote-votekick-not-enough-eligible = Недостатньо гравців, які можуть голосувати: { $voters }/{ $requirement }
ui-vote-votekick-server-cancelled = Голосування за виключення { $target } було скасовано сервером.
pirate-vote-map-preset-changed = Режим змінився під час голосування за мапу. Для поточного режиму можна оголосити нове голосування.
