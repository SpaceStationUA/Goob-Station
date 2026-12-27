station-goal-console-title = Цілі станції
station-goal-console-active-header = Активні цілі
station-goal-console-active-count = Обрано { $count } з { $max }
station-goal-console-free-slot = Вільне місце для цілі
station-goal-console-no-station = Консоль не під’єднана до станції.
station-goal-console-offers = Пропозиції Центрального командування
station-goal-console-no-offers = Зараз Центральне командування не має нових завдань.
station-goal-console-refresh = Нові пропозиції через { $time }
station-goal-console-refresh-paused = Під час голосування пропозиції не змінюються
station-goal-console-vote-hint = Командування може оголосити голосування за наступну ціль.
station-goal-console-vote-running = Залишилося { $time }. Проголосували { $cast } з { $voters } членів командування.
station-goal-console-start-vote = Почати голосування
station-goal-console-print = Друкувати цілі
station-goal-console-vote = Голосувати ({ $count })
station-goal-console-objectives = Завдання
station-goal-completed-kinds = Зараховано видів
station-goal-console-reward-department = Кожному відділу
station-goal-console-reward-personal = Кожному працівнику
station-goal-console-credits = { $amount } кр.
station-goal-console-time-limit = Час на виконання
station-goal-console-time-left = Залишилося
station-goal-console-minutes = { $minutes } хв
station-goal-console-unavailable = Ціль перетинається з активною або вже немає вільних місць.
station-goal-console-vote-unavailable = Зараз немає цілей для голосування.
station-goal-console-not-eligible = Голосувати може лише командування станції.
station-goal-console-access-denied = Доступ заборонено.

station-goal-announcement-sender = Центральне командування
station-goal-announcement-activated = Станція обрала ціль «{ $name }». Залучені відділи — { $departments }. Командування може роздрукувати завдання на консолі зв’язку через меню «Цілі станції».
station-goal-announcement-completed = Станція досягла цілі «{ $name }». Залучені відділи ({ $departments }) отримують по { $departmentReward } кредитів, а їхні працівники — по { $personalReward } кредитів.
station-goal-announcement-failed = Час на виконання завдання «{ $name }» минув. Центральне командування відкликало замовлення.
station-goal-reward-message = Ви отримали { $amount } кредитів за виконання завдання «{ $goal }».

station-goal-paper-name = цілі станції
station-goal-paper-header = [head=2]Цілі станції «{ $station }»[/head]
station-goal-paper-none = Станція не має активних цілей.
station-goal-paper-goal = [head=3]{ $name }[/head]
station-goal-paper-departments = [bold]Залучені відділи[/bold] — { $departments }
station-goal-paper-objectives = [bold]Завдання[/bold]
station-goal-paper-objective = • { $text } ({ $current }/{ $target })
station-goal-paper-sales = • { $text } { station-goal-completed-kinds } — { $current }/{ $target }.
station-goal-paper-deadline = [bold]Залишилося[/bold] { $minutes } хв
station-goal-paper-rewards = [bold]Винагорода[/bold] — { $departmentReward } кр. кожному відділу та { $personalReward } кр. кожному працівнику

station-goal-food-supply-name = Обіди для підрозділу НТ
station-goal-food-supply-description = Підрозділ НаноТрейзен прямує через наш сектор. Приготуйте для нього різноманітні страви й відправте їх через карго.
station-goal-food-supply-objective = Продайте цілі страви { $kinds } різних видів. Вид зараховується після продажу { $amount } порцій. Нарізані шматочки й плоди не враховуються.
station-goal-exotic-harvest-name = Екзотичний урожай
station-goal-exotic-harvest-description = Центральне командування укладає каталог рослин. Виростіть різні культури, виведіть мутації та відправте врожай через карго.
station-goal-exotic-harvest-objective = Продайте плоди { $kinds } різних видів. Вид зараховується після продажу { $amount } плодів.
station-goal-artifact-shipment-name = Дослідження артефактів
station-goal-artifact-shipment-description = Дослідницькому підрозділу потрібні інопланетні артефакти. Знайдіть їх, дослідіть і продайте через карго.
station-goal-artifact-shipment-objective = Продайте інопланетні артефакти (кількість: { $amount }).

cmd-stationgoal-desc = Керує цілями станції.
cmd-stationgoal-help = stationgoal list | refresh | vote | propose <доручення для сервісу й карго> | activate <ціль> | progress <ключ> [значення] | complete <ціль> | cancel <ціль>

station-goal-command-name = Доручення Центрального командування
station-goal-command-proposed = ПЦК пропонує завдання для сервісу й карго. { $request } Командування станції може обрати його на голосуванні.
station-goal-command-objective = Виконайте доручення та зверніться до ПЦК за підтвердженням.
station-goal-ledger = Премія за завдання «{ $goal }»
