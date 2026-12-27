bank-account-number = Рахунок №{$number}
bank-balance-markup = [font size=14]Баланс: [color=#e8c45a]{$balance} спесо[/color][/font]
bank-history-entry-credit = [color=#7a7a7a]{$time}[/color] [color=#6fd16f]+{$amount}[/color] {$description}
bank-history-entry-debit = [color=#7a7a7a]{$time}[/color] [color=#e05a5a]-{$amount}[/color] {$description}
bank-transaction-opening = Початковий баланс
bank-transaction-payroll = Зарплата
bank-transaction-bonus = Премія
bank-transaction-bonus-reason = Премія: {$reason}
bank-transaction-atm-deposit = Внесення готівки через банкомат
bank-transaction-atm-withdraw = Зняття готівки в банкоматі
bank-transaction-cargo-order = Замовлення в карго: {$product}
bank-transaction-cargo-refund = Повернення коштів за скасоване замовлення в карго: {$product}
bank-transaction-cargo-partial-refund = Часткове повернення коштів за замовлення в карго: {$product}
bank-program-name = Нанобанк
bank-program-no-account = До вставленої ID-картки не прив’язано банківського рахунку.
bank-program-last-paycheck = Остання виплата: {$amount} спесо
bank-program-next-payday = Наступна виплата за {$minutes} {$minutes ->
    [one] хвилину
    [few] хвилини
   *[other] хвилин
}
bank-program-history-header = Останні операції
atm-window-title = Банкомат
atm-window-no-account = Надягніть або візьміть у руку ID-картку з прив’язаним банківським рахунком.
atm-window-amount = Сума до зняття
atm-window-withdraw = Зняти
atm-window-deposit-hint = Щоб поповнити рахунок, застосуйте спесо до банкомата.
atm-no-account = Банкомат не знаходить рахунку, прив’язаного до вашої ID-картки.
atm-deposited = Внесено {$amount} спесо. Баланс: {$balance}.
payroll-notification-header = Виплата зарплати
payroll-notification-body = Вам нараховано {$amount} спесо. Баланс: {$balance}.
payroll-bonus-notification-header = Отримано премію
payroll-announcement-sender = Бухгалтерія
payroll-shortfall-announcement = У скарбниці станції забракло коштів на повну виплату зарплати. Екіпаж отримав {$percent}% належної суми.
payroll-console-title = Зарплатна відомість
payroll-console-card-slot = Картка для прив’язки
payroll-console-treasury = Скарбниця: [color=#e8c45a]{$amount}[/color]
payroll-console-reserve = Резерв на зарплати: [color=#e8c45a]{$amount}[/color]
payroll-console-next-payday = До виплати: {$minutes} хв {$seconds} с
payroll-console-card-header = Гніздо для картки
payroll-console-card-none = [color=#7a7a7a]Вставте ID-картку, щоб прив’язати її до рахунку.[/color]
payroll-console-card-linked = {$name}, прив’язано до рахунку №{$number}
payroll-console-card-unlinked = {$name}, [color=#e05a5a]рахунок не прив’язано[/color]
payroll-console-department-info = Зарплату отримують {$count} із {$total}, за виплату — {$cost}
payroll-console-department-info-unassigned = {$total} {$total ->
    [one] рахунок
    [few] рахунки
   *[other] рахунків
} без відділу для нарахування зарплати
payroll-console-unassigned = Без відділу
payroll-console-wage = Базова ставка
payroll-console-set = Встановити
payroll-console-search = Пошук за ім’ям, посадою чи номером рахунку
payroll-console-payable-only = Лише із зарплатою
payroll-console-percent = {$value}%
payroll-console-employee-pay-short = Далі: {$amount}
payroll-console-employee-pay = Наступна виплата: {$projected} · Попередня: {$last}
payroll-console-no-selection = [color=#7a7a7a]Оберіть члена екіпажу, щоб змінити зарплату, видати премію або прив’язати картку.[/color]
payroll-console-detail-name = [font size=14][bold]{$name}[/bold][/font]
payroll-console-status-payable = [color=#6fd16f]Отримує зарплату[/color]
payroll-console-status-unpaid = [color=#e05a5a]Без виплат[/color] [color=#7a7a7a](смерть, втрата з’єднання або відсутність відділу для нарахувань)[/color]
payroll-console-multiplier = Множник зарплати
payroll-console-bonus-header = Премія
payroll-console-bonus = Виплатити премію
payroll-console-bonus-amount = Сума премії
payroll-console-bonus-reason = Підстава для премії
payroll-console-link = Прив’язати вставлену картку
payroll-console-unlink = Відв’язати картку
payroll-console-link-taken = Цю ID-картку вже прив’язано до іншого рахунку. Спершу відв’яжіть її від нього.
payroll-console-detail-card-linked = Картка: [color=#6fd16f]прив’язана[/color]
payroll-console-detail-card-none = Картка: [color=#e05a5a]відсутня, рахунок заблоковано[/color]
payroll-console-multiplier-self = Ви не можете змінити власну зарплату.
payroll-console-access-denied = Доступ заборонено.
payroll-console-bonus-self = Ви не можете видати премію собі.
payroll-console-bonus-failed = На цю премію в скарбниці не вистачить коштів без використання резерву на зарплати.
personal-order-no-account = Для замовлення потрібна ID-картка з прив’язаним банківським рахунком.
personal-order-insufficient-funds = Недостатньо коштів. Замовлення коштує {$cost} спесо, а у вас {$balance}.
personal-order-refund-header = Повернення коштів від карго
personal-order-console-account = [bold]{$name}[/bold] [font="Monospace"]\[#{$number}\][/font]
personal-order-console-no-account = [color=#e05a5a]Банківський рахунок не прив’язано[/color]
cargo-console-menu-points-amount-reserved = ${$amount} [color=#7a7a7a](${$reserved} у резерві на зарплати)[/color]
cargo-console-menu-order-row-prepaid = {$title} (оплачено наперед)
cargo-console-order-menu-prepay-button = Оплатити наперед
bank-transaction-vending = Торговий автомат: {$item}
cash-credit-inserted = Внесено {$amount} спесо. Доступно: {$credit}.
economy-payment-no-account = Ціна — {$price} спесо. Внесіть готівку або візьміть ID-картку з прив’язаним банківським рахунком.
economy-payment-insufficient = Ціна — {$price} спесо, а на вашому рахунку лише {$balance}.
vending-machine-keypad-price = ЦІНА
vending-machine-keypad-credit = ВНЕСЕНО
vending-machine-keypad-coin-return = ПОВЕРНУТИ
vending-machine-keypad-price-tag = ${$price}
vending-machine-keypad-free = БЕЗКОШТОВНО
bank-transaction-materials = Матеріали: {$amount} × {$material}
global-silo-title = Сховище матеріалів станції
global-silo-material = Матеріал
global-silo-price-header = Ціна за лист
global-silo-empty = Сховище порожнє.
global-silo-set = Встановити
global-silo-price-denied = Лише квартирмейстер може змінювати ціни на матеріали.
global-silo-eject-header = Видати листи
global-silo-eject = ×{$sheets}
global-silo-eject-denied = Для видачі матеріалів потрібен доступ до карго.
material-dispenser-title = Автомат видачі матеріалів
material-dispenser-unlinked = Не знайдено сховища матеріалів станції.
material-dispenser-empty = Сховище станції порожнє.
material-dispenser-stock = У наявності: {$sheets}
material-dispenser-price = По {$price} за штуку
material-dispenser-buy = {$amount}
material-dispenser-credit = Готівка: [color=#e8c45a]{$credit}[/color]
material-dispenser-return-cash = Повернути готівку
material-dispenser-out-of-stock = У сховищі немає стільки матеріалу.
bank-transaction-recycling = Переробка
trash-recycler-title = Переробний автомат
trash-recycler-credit = Нараховано: [color=#e8c45a]{$credit}[/color]
trash-recycler-rate = {$pay} спесо за предмет
trash-recycler-deposit = Зарахувати на ID-картку
trash-recycler-cash = Видати готівку
payment-terminal-title = Платіжний термінал
payment-terminal-link = Прив’язати мою ID-картку
payment-terminal-unlink = Відв’язати
payment-terminal-owner = Одержувач: [bold]{$name}[/bold] [color=#7a7a7a]№{$number}[/color]
payment-terminal-unlinked = [color=#e05a5a]Рахунок не прив’язано[/color]
payment-terminal-pending = До сплати [color=#e8c45a]{$amount} спесо[/color] {$memo}
payment-terminal-idle = [color=#7a7a7a]Суму до сплати не вказано.[/color]
payment-terminal-amount = Сума
payment-terminal-memo = За що?
payment-terminal-charge = Виставити рахунок
payment-terminal-cancel = Скасувати
payment-terminal-no-account = Не знайдено прив’язаного банківського рахунку.
payment-terminal-self = Ви не можете платити собі.
payment-terminal-insufficient = Відхилено. Потрібно {$amount} спесо, на рахунку є {$balance}.
payment-terminal-not-enough-cash = Готівки не вистачає. До сплати {$amount} спесо.
payment-terminal-paid = Сплачено {$amount} спесо.
payment-terminal-cash = готівка
payment-terminal-transaction-out = Платіж на користь {$name}
payment-terminal-transaction-in = Платіж від {$name}
payment-terminal-transaction-cash = Оплата готівкою
payment-terminal-notification-header = Отримано платіж
payment-terminal-notification-body = Від {$name} надійшло {$amount} спесо.
payment-terminal-examine-idle = Термінал налаштовано на приймання платежів на користь [bold]{$owner}[/bold].
payment-terminal-examine-pending = Запит на сплату [color=#e8c45a]{$amount} спесо[/color] на користь [bold]{$owner}[/bold]. {$memo}
personal-order-cancel-denied = Скасувати це замовлення може лише той, хто його оплатив.
nano-chat-money-tooltip = Переказати гроші
nano-chat-money-placeholder = Сума переказу
nano-chat-money-content = Вам надіслано {$amount} спесо
nano-chat-money-sent = Надіслано [color=#e8c45a]{$amount} спесо[/color]
    {$status}
nano-chat-money-received = Отримано [color=#e8c45a]{$amount} спесо[/color]
    {$status}
nano-chat-money-status-none = [color=#e05a5a]Не доставлено[/color]
nano-chat-money-status-pending = [color=#7a7a7a]Очікує на прийняття[/color]
nano-chat-money-status-accepted = [color=#6fd16f]Прийнято[/color]
nano-chat-money-status-declined = [color=#e05a5a]Відхилено[/color]
nano-chat-money-status-cancelled = [color=#7a7a7a]Скасовано[/color]
nano-chat-money-accept = Прийняти
nano-chat-money-decline = Відхилити
nano-chat-money-cancel = Скасувати
nano-chat-money-no-account = До цієї ID-картки не прив’язано банківського рахунку.
nano-chat-money-insufficient = Вам бракує коштів для переказу {$amount} спесо. Баланс: {$balance}.
bank-transaction-nanochat-out = Переказ через НаноЧат на №{$number}
bank-transaction-nanochat-in = Переказ через НаноЧат від {$name}
bank-transaction-nanochat-refund = Повернення переказу через НаноЧат
