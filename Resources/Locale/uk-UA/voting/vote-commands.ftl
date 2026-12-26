### Voting system related console commands

## 'createvote' command

cmd-createvote-desc = Створити голосування
cmd-createvote-help = Використовуйте: createvote <'restart'|'preset'|'map'>
cmd-createvote-cannot-call-vote-now = Ви не можете зараз викликати голосування!
cmd-createvote-invalid-vote-type = Неправильний тип голосування
cmd-createvote-arg-vote-type = <тип голосування>

## команда 'customvote'
cmd-customvote-desc = Створити власне голосування
cmd-customvote-help = Використовуйте: customvote <title> <option1> <option2> [option3...]
cmd-customvote-on-finished-tie = Голосування '{$title}' завершено: нічия між {$ties}!
cmd-customvote-on-finished-win = Голосування '{$title}' завершено: перемагає {$winner}!
cmd-customvote-arg-title = <назва>
cmd-customvote-arg-option-n = <варіант{ $n }>

## 'vote' command
cmd-vote-desc = Проголосувати в активному голосуванні
cmd-vote-help = vote <voteId> <option>
cmd-vote-cannot-call-vote-now = Ви не можете зараз викликати голосування!
cmd-vote-on-execute-error-must-be-player = Команда доступна лише гравцям
cmd-vote-on-execute-error-invalid-vote-id = Недійсний ID голосування
cmd-vote-on-execute-error-invalid-vote-options = Недійсні варіанти для голосування
cmd-vote-on-execute-error-invalid-vote = Недійсне голосування
cmd-vote-on-execute-error-invalid-option = Недійсний варіант

## 'listvotes' command
cmd-listvotes-desc = Показує активні голосування
cmd-listvotes-help = Використання: listvotes

## 'cancelvote' command
cmd-cancelvote-desc = Скасовує активне голосування
cmd-cancelvote-help = Використовуйте: cancelvote <id>
                      Ви можете отримати ID голосування за допомогою команди: listvotes.
cmd-cancelvote-error-invalid-vote-id = Недійсний ID голосування
cmd-cancelvote-error-missing-vote-id = Відсутній ID
cmd-cancelvote-arg-id = <id>