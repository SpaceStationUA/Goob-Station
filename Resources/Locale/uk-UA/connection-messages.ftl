whitelist-not-whitelisted = Вас немає в білому списку.

# proper handling for having a min/max or not
whitelist-playercount-invalid = {$min ->
    [0] Білий список діє, коли на сервері менш як {$max} гравців.
    *[other] {$max ->
        [2147483647] Білий список діє, коли на сервері більш як {$min} гравців. Спробуйте приєднатися пізніше.
       *[other] Білий список діє, коли на сервері більш як {$min} і менш як {$max} гравців. Спробуйте приєднатися пізніше.
    }
}
whitelist-not-whitelisted-rp = Вас немає в білому списку. Якщо ви досвідчений гравець, подайте заявку в нашому Discord за посиланням у лаунчері.
cmd-whitelistadd-desc = Додає гравця із зазначеним ніком до білого списку.
cmd-whitelistadd-help = Використання: whitelistadd <нік або ID користувача>
cmd-whitelistadd-existing = {$username} уже в білому списку!
cmd-whitelistadd-added = {$username} додано до білого списку
cmd-whitelistadd-not-found = Не вдалося знайти «{$username}»
cmd-whitelistadd-arg-player = [гравець]
cmd-whitelistremove-description = Вилучає гравця із зазначеним ніком із білого списку.
cmd-whitelistremove-help = Використання: whitelistremove <нік або ID користувача>
cmd-whitelistremove-existing = {$username} немає в білому списку!
cmd-whitelistremove-removed = {$username} вилучено з білого списку
cmd-whitelistremove-not-found = Не вдалося знайти «{$username}»
cmd-whitelistremove-arg-player = [гравець]
cmd-kicknonwhitelisted-description = Від’єднує від сервера всіх гравців, яких немає в білому списку.
cmd-kicknonwhitelisted-help = Використання: kicknonwhitelisted
ban-banned-permanent = Бан безстроковий. Щоб його зняти, потрібно подати апеляцію.
ban-banned-permanent-appeal = Бан безстроковий. Подати апеляцію можна тут: {$link}
ban-expires = Тривалість бану: {$duration} хв. Дата й час завершення: {$time} (UTC).
ban-banned-1 = Ви або інший користувач цього пристрою чи мережі забанені на цьому сервері.
ban-banned-2 = Адміністратор: "{$adminName}"
ban-banned-3 = Причина бану: "{$reason}"
ban-banned-4 = Спроби обійти бан, наприклад створивши новий обліковий запис, буде зафіксовано.
soft-player-cap-full = Сервер повний!
panic-bunker-account-denied = На сервері ввімкнено режим бункера. Вхід тимчасово обмежено. Спробуйте пізніше.
panic-bunker-account-denied-reason = На сервері ввімкнено режим бункера. Вхід обмежено. {$reason}
panic-bunker-account-reason-account = З вашого першого входу на цей сервер має минути щонайменше {$minutes} хв.
panic-bunker-account-reason-overall = Загальний час гри на сервері має перевищувати {$minutes} хв.
cmd-whitelistremove-desc = Видаляє гравця з вказаним іменем користувача з білого списку сервера.
cmd-kicknonwhitelisted-desc = Виганяє з сервера всіх гравців, які не входять до білого списку.
whitelist-playtime = Щоб приєднатися, потрібно зіграти на цьому сервері щонайменше {$minutes} хв.
whitelist-player-count = Цей сервер зараз не приймає гравців. Будь ласка, спробуйте пізніше.
whitelist-notes = Ви маєте забагато зауважень від адміністрації, щоб приєднатися. Переглянути їх можна за допомогою команди /adminremarks у чаті.
whitelist-manual = Вас не внесено до білого списку на цьому сервері.
whitelist-blacklisted = Вас внесено до чорного списку цього сервера.
whitelist-always-deny = Вам не дозволено приєднатися до цього сервера.
whitelist-fail-prefix = Вхід обмежено. {$msg}
whitelist-misconfigured = Сервер неправильно налаштований і не приймає гравців. Будь ласка, зв'яжіться з власником сервера і повторіть спробу пізніше.
cmd-blacklistadd-desc = Додає гравця з вказаним іменем користувача до чорного списку сервера.
cmd-blacklistadd-help = Використання: blacklistadd <ім'я користувача>
cmd-blacklistadd-existing = {$username} вже в чорному списку!
cmd-blacklistadd-added = {$username} додано до чорного списку
cmd-blacklistadd-not-found = Не вдалося знайти '{$username}'
cmd-blacklistadd-arg-player = [гравець]
cmd-blacklistremove-desc = Видаляє гравця з заданим іменем користувача з чорного списку сервера.
cmd-blacklistremove-help = Використання: blacklistremove <ім'я користувача>
cmd-blacklistremove-existing = {$username} не в чорному списку!
cmd-blacklistremove-removed = {$username} видалено з чорного списку
cmd-blacklistremove-not-found = Не вдалося знайти '{$username}'
cmd-blacklistremove-arg-player = [гравець]
baby-jail-account-denied = Це сервер для новачків, призначений для нових гравців і тих, хто хоче їм допомогти. Нові підключення від акаунтів, які є надто старими або не входять до білого списку, не приймаються. Перевірте інші сервери та побачте все, що може запропонувати Space Station 14. Приємної гри!
baby-jail-account-denied-reason = Це сервер для новачків і тих, хто хоче їм допомогти. Нові підключення від надто старих акаунтів або акаунтів, яких немає в білому списку, не приймаються. Ознайомтеся з іншими серверами та відкрийте для себе все, що може запропонувати Space Station 14. Приємної гри! Причина: "{$reason}"
baby-jail-account-reason-account = Ваш акаунт Space Station 14 застарілий. Він має бути молодшим, ніж {$hours} годин
baby-jail-account-reason-overall = Ваш загальний час гри на сервері не повинен перевищувати {$hours} годин
generic-misconfigured = Сервер неправильно налаштований і не приймає гравців. Будь ласка, зв'яжіться з власником сервера і спробуйте пізніше.
ipintel-server-ratelimited = Цей сервер використовує систему аудиту із зовнішньою верифікацією, але сервер досяг максимального ліміту перевірок у зовнішньому сервісі. Зверніться до адміністрації сервера, щоб повідомити про це й отримати подальшу допомогу, або спробуйте пізніше.
ipintel-unknown = Цей сервер використовує систему аудиту із зовнішньою верифікацією, але під час перевірки вашого з'єднання сталася помилка. Зверніться до адміністрації сервера, щоб повідомити про це й отримати подальшу допомогу, або спробуйте пізніше.
ipintel-suspicious = Схоже, ви намагаєтеся підключитися через датацентр, проксі, VPN або інше підозріле з'єднання. З адміністративних причин ми не дозволяємо грати з такими підключеннями. Якщо у вас увімкнений VPN або подібний сервіс, вимкніть його й спробуйте підключитися знову, або зверніться до адміністрації сервера по допомогу, якщо вважаєте це помилкою чи вам потрібно використовувати такі сервіси для гри.
hwid-required = Ваш клієнт відмовився надіслати ідентифікатор обладнання. Будь ласка, зв'яжіться з командою адміністрації для подальшої допомоги.