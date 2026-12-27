### Interaction Messages

# System

## When trying to ingest without the required utensil... but you gotta hold it
ingestion-you-need-to-hold-utensil = Спершу візьміть у руки { $utensil ->
    [fork] виделку
    [spoon] ложку
    [knife] ніж
   *[other] потрібне столове приладдя
    }!
ingestion-try-use-is-empty = {CAPITALIZE(THE($entity))} порожня!
ingestion-try-use-wrong-utensil = Щоб {$verb} «{THE($food)}», потрібне інше приладдя. {CAPITALIZE($utensil)} не підходить.
ingestion-remove-mask = Спочатку вам потрібно зняти {$entity}
ingestion-you-cannot-ingest-any-more = Ви більше не можете {$verb}!
ingestion-other-cannot-ingest-any-more = {CAPITALIZE(SUBJECT($target))} більше не може {$verb}!
ingestion-cant-digest = Ви не можете перетравити {THE($entity)}!
ingestion-cant-digest-other = {CAPITALIZE(SUBJECT($target))} не може перетравити {THE($entity)}!
ingestion-verb-food = Їсти
ingestion-verb-drink = Пити
edible-nom = Ням. {$flavors}
edible-nom-other = Ням.
edible-slurp = Хлюп. {$flavors}
edible-slurp-other = Хлюп.
edible-swallow = Ви ковтаєте { THE($food) }
edible-gulp = Ковток. {$flavors}
edible-gulp-other = Ковток.
edible-has-used-storage = Ви не можете {$verb} { THE($food) }, якщо всередині зберігається предмет
edible-noun-edible = їстівне
edible-noun-food = їжа
edible-noun-drink = напій
edible-noun-pill = пігулка
edible-verb-edible = спожити
edible-verb-food = їсти
edible-verb-drink = пити
edible-verb-pill = ковтати
edible-force-feed = {CAPITALIZE(THE($user))} намагається змусити вас щось {$verb}!
edible-force-feed-success = {CAPITALIZE(THE($user))} змусив вас щось {$verb}! {$flavors}
edible-force-feed-success-user = Ви успішно годуєте {THE($target)}