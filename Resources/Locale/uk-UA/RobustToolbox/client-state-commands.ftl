# Loc strings for various entity state & client-side PVS related commands

cmd-reset-ent-help = Використання: resetent <UID сутності>
cmd-reset-ent-desc = Повертає сутність до останнього стану, отриманого від сервера. Це також стосується сутностей, від'єднаних у нульовий простір.
cmd-reset-all-ents-help = Використання: resetallents
cmd-reset-all-ents-desc = Повертає всі сутності до останнього стану, отриманого від сервера. Це стосується лише сутностей, не від'єднаних у нульовий простір.
cmd-detach-ent-help = Використання: detachent <UID сутності>
cmd-detach-ent-desc = Від'єднує сутність у нульовий простір, ніби вона вийшла за межі PVS.
cmd-local-delete-help = Використання: localdelete <UID сутності>
cmd-local-delete-desc = Видаляє сутність. На відміну від звичайної команди видалення, діє лише на КЛІЄНТІ. Якщо сутність не є клієнтською, це, ймовірно, спричинить помилки.
cmd-full-state-reset-help = Використання: fullstatereset
cmd-full-state-reset-desc = Відкидає всю інформацію про стан сутностей і запитує повний стан у сервера.