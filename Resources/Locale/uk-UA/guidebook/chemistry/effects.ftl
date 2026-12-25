reagent-effect-guidebook-create-entity-reaction-effect = { $chance ->
        *[other] створює
    } { $amount ->
        *[other] {$amount} ($entname)
    }
reagent-effect-guidebook-explosion-reaction-effect = { $chance ->
        [1] Спричиняє
        *[other] спричинити
    } вибух
reagent-effect-guidebook-emp-reaction-effect = { $chance ->
        [1] Спричиняє
        *[other] спричинити
    } електромагнітний імпульс
reagent-effect-guidebook-foam-area-reaction-effect = { $chance ->
        [1] Створює
        *[other] створити
    } велику кількість піни
reagent-effect-guidebook-satiate-thirst = { $chance ->
        [1] втамовує
        *[other] втамувати
    } { $relative ->
        [1] спрагу із середньою швидкістю
        *[other] спрагу з {NATURALFIXED($relative, 3)}x середньою швидкістю
    }
reagent-effect-guidebook-satiate-hunger = { $chance ->
        [1] втамовує
        *[other] втамувати
    } { $relative ->
        [1] голод із середньою швидкістю
        *[other] голод з {NATURALFIXED($relative, 3)}x середньою швидкістю
    }
reagent-effect-guidebook-health-change = { $chance ->
        [1] { $healsordeals ->
                [heals] Зцілює
                [deals] Завдає шкоди
                *[both] Змінює здоров'я на
             }
        *[other] { $healsordeals ->
                    [heals] зцілити
                    [deals] завдати шкоди
                    *[both] змінити здоров'я на
                 }
    } { $changes }
reagent-effect-guidebook-status-effect = { $type ->
        [add]   { $chance ->
                    [1] Спричиняє
                    *[other] спричинити
                } {LOC($key)} щонайменше на {NATURALFIXED($time, 3)} {MANY("second", $time)} з накопиченням
        *[set]  { $chance ->
                    [1] Спричиняє
                    *[other] спричинити
                } {LOC($key)} щонайменше на {NATURALFIXED($time, 3)} {MANY("second", $time)} без накопичення
        [remove]{ $chance ->
                    [1] Прибирає
                    *[other] прибрати
                } {NATURALFIXED($time, 3)} {MANY("second", $time)} {LOC($key)}
    }
reagent-effect-guidebook-activate-artifact = { $chance ->
        [1] Намагається
        *[other] спробувати
    } активувати артефакт
reagent-effect-guidebook-set-solution-temperature-effect = { $chance ->
        [1] Встановлює
        *[other] встановити
    } температуру розчину рівно на {NATURALFIXED($temperature, 2)}k
reagent-effect-guidebook-adjust-solution-temperature-effect = { $chance ->
        [1] { $deltasign ->
                [1] Нагріває
                *[-1] Охолоджує
            }
        *[other]
            { $deltasign ->
                [1] нагріти
                *[-1] охолодити
            }
    } розчин, доки його температура не досягне { $deltasign ->
                [1] не більше {NATURALFIXED($maxtemp, 2)}k
                *[-1] не менше {NATURALFIXED($mintemp, 2)}k
            }
reagent-effect-guidebook-adjust-reagent-reagent = { $chance ->
        [1] { $deltasign ->
                [1] Додає
                *[-1] Видаляє
            }
        *[other]
            { $deltasign ->
                [1] додати
                *[-1] видалити
            }
    } {NATURALFIXED($amount, 2)}u {$reagent} { $deltasign ->
        [1] до
        *[-1] з
    } розчину
reagent-effect-guidebook-adjust-reagent-group = { $chance ->
        [1] { $deltasign ->
                [1] Додає
                *[-1] Видаляє
            }
        *[other]
            { $deltasign ->
                [1] додати
                *[-1] видалити
            }
    } {NATURALFIXED($amount, 2)}u реагентів з групи {$group} { $deltasign ->
            [1] до
            *[-1] з
        } розчину
reagent-effect-guidebook-adjust-temperature = { $chance ->
        [1] { $deltasign ->
                [1] Додає
                *[-1] Видаляє
            }
        *[other]
            { $deltasign ->
                [1] додати
                *[-1] видалити
            }
    } {POWERJOULES($amount)} тепла { $deltasign ->
            [1] до
            *[-1] з
        }
        тіла, в якому перебуває реагент
reagent-effect-guidebook-chem-cause-disease = { $chance ->
        [1] Спричиняє
        *[other] спричинити
    } хворобу { $disease }
reagent-effect-guidebook-chem-cause-random-disease = { $chance ->
        [1] Спричиняє
        *[other] спричинити
    } хвороби { $diseases }
reagent-effect-guidebook-jittering = { $chance ->
        [1] Спричиняє
        *[other] спричинити
    } тремтіння
reagent-effect-guidebook-chem-clean-bloodstream = { $chance ->
        [1] очищає
        *[other] очистити
    } кровотік від інших хімічних речовин
reagent-effect-guidebook-cure-disease = { $chance ->
        [1] Лікує
        *[other] вилікувати
    } хвороби
reagent-effect-guidebook-cure-eye-damage = { $chance ->
        [1] { $deltasign ->
                [1] Завдає
                *[-1] Зцілює
            }
        *[other]
            { $deltasign ->
                [1] завдати
                *[-1] вилікувати
            }
    } пошкодження очей
reagent-effect-guidebook-chem-vomit = { $chance ->
        [1] Спричиняє
        *[other] спричинити
    } блювання
reagent-effect-guidebook-create-gas = { $chance ->
        [1] створює
        *[other] створити
    } { $moles } { $moles ->
        [1] моль
        *[other] молів
    } { $gas }
reagent-effect-guidebook-drunk = { $chance ->
        [1] Спричиняє
        *[other] спричинити
    } сп'яніння
reagent-effect-guidebook-electrocute = { $chance ->
        [1] Б'є струмом
        *[other] вдарити струмом
    } метаболізатор протягом {NATURALFIXED($time, 3)} {MANY("second", $time)}
reagent-effect-guidebook-extinguish-reaction = { $chance ->
        [1] гасить
        *[other] загасити
    } вогонь
reagent-effect-guidebook-flammable-reaction = { $chance ->
        [1] Збільшує
        *[other] збільшити
    } займистість
reagent-effect-guidebook-ignite = { $chance ->
        [1] запалює
        *[other] підпалити
    } метаболізатор
reagent-effect-guidebook-make-sentient = { $chance ->
        [1] робить
        *[other] зробити
    } метаболізатор розумним
reagent-effect-guidebook-make-polymorph = { $chance ->
        [1] Перетворює
        *[other] перетворити
    } метаболізатор на { $entityname }
reagent-effect-guidebook-modify-bleed-amount = { $chance ->
        [1] { $deltasign ->
                [1] Спричиняє
                *[-1] Зменшує
            }
        *[other] { $deltasign ->
                    [1] спричинити
                    *[-1] зменшити
                 }
    } кровотечу
reagent-effect-guidebook-modify-blood-level = { $chance ->
        [1] { $deltasign ->
                [1] Збільшує
                *[-1] Зменшує
            }
        *[other] { $deltasign ->
                    [1] збільшити
                    *[-1] зменшити
                 }
    } рівень крові
reagent-effect-guidebook-paralyze = { $chance ->
        [1] паралізує
        *[other] паралізувати
    } метаболізатор принаймні на {NATURALFIXED($time, 3)} {MANY("second", $time)}
reagent-effect-guidebook-movespeed-modifier = { $chance ->
        [1] Змінює
        *[other] змінити
    } швидкість руху на {NATURALFIXED($walkspeed, 3)}x принаймні на {NATURALFIXED($time, 3)} {MANY("second", $time)}
reagent-effect-guidebook-reset-narcolepsy = { $chance ->
        [1] Тимчасово стримує
        *[other] тимчасово стримати
    } нарколепсію
reagent-effect-guidebook-wash-cream-pie-reaction = { $chance ->
        [1] змиває
        *[other] змити
    } кремовий пиріг з обличчя
reagent-effect-guidebook-cure-zombie-infection = { $chance ->
        [1] Лікує
        *[other] вилікувати
    } поточну зомбі-інфекцію
reagent-effect-guidebook-cause-zombie-infection = { $chance ->
        [1] Заражає
        *[other] заразити
    } особу зомбі-інфекцією
reagent-effect-guidebook-innoculate-zombie-infection = { $chance ->
        [1] Лікує
        *[other] вилікувати
    } поточну зомбі-інфекцію та забезпечує імунітет до майбутніх інфекцій
reagent-effect-guidebook-reduce-rotting = { $chance ->
        [1] Регенерує
        *[other] регенерувати
    } {NATURALFIXED($time, 3)} {MANY("second", $time)} гниття
reagent-effect-guidebook-missing = { $chance ->
        [1] Спричиняє
        *[other] спричинити
    } невідомий ефект, оскільки його ще ніхто не описав
reagent-effect-guidebook-chem-reroll-psionic = { $chance ->
        [1] Дозволяє
        *[other] дозволити
    } шанс отримати іншу псіонічну силу
reagent-effect-guidebook-chem-mindbreak = { $chance ->
        [1] Назавжди руйнує
        *[other] назавжди зруйнувати
    } свідомість цілі, позбавляючи всієї псіоніки та псіонічного потенціалу
reagent-effect-guidebook-smoke-area-reaction-effect = { $chance ->
        [1] створює
        *[other] створити
    } велику кількість диму
reagent-effect-guidebook-purify-evil = Очищає від злих сил
reagent-effect-guidebook-plant-diethylamine = { $chance ->
      [1] Збільшує
      *[other] збільшити
    } тривалість життя та/або базове здоров'я рослини з імовірністю 10% для кожного
reagent-effect-guidebook-plant-robust-harvest = { $chance ->
        [1] Збільшує
        *[other] збільшити
    } потужність рослини на {$increase} до максимальної величини {$limit}. При досягненні потужності {$seedlesstreshold} рослина втрачає насіння. Спроба додати потужність понад {$limit} може спричинити зниження врожаю з ймовірністю 10%
reagent-effect-guidebook-plant-seeds-add = { $chance ->
        [1] Відновлює
        *[other] відновити
    } насіння рослини
reagent-effect-guidebook-plant-seeds-remove = { $chance ->
        [1] Видаляє
        *[other] видалити
    } насіння рослини
reagent-effect-guidebook-stamina-change = { $chance ->
        [1] { $deltasign ->
                [-1] Збільшує
                *[1] Зменшує
            }
        *[other] { $deltasign ->
                    [-1] збільшити
                    *[1] зменшити
                 }
    } витривалість на {$amount} балів
reagent-effect-guidebook-chem-restorereroll-psionic = { $chance ->
        [1] Відновлює
        *[other] відновити
    } здатність отримувати користь від реагентів, що відкривають розум
reagent-effect-guidebook-flash-reaction-effect = { $chance ->
        [1] Спричиняє
        *[other] спричинити
    } сліпучий спалах
reagent-effect-guidebook-area-reaction = { $chance ->
        [1] Спричиняє
        *[other] спричинити
    } реакцію диму або піни на {NATURALFIXED($duration, 3)} {MANY("секунду", "секунди", "секунд", $duration)}
reagent-effect-guidebook-add-to-solution-reaction = { $chance ->
        [1] Спричиняє
        *[other] спричинити
    } додавання хімікатів, застосованих до об'єкта, до його внутрішнього контейнера з розчином
reagent-effect-guidebook-plant-attribute = { $chance ->
        [1] Регулює
        *[other] регулювати
    } {$attribute} на [color={$colorName}]{$amount}[/color]
reagent-effect-guidebook-plant-cryoxadone = { $chance ->
        [1] Омолоджує
        *[other] омолодити
    } рослину, залежно від її віку та часу росту
reagent-effect-guidebook-plant-phalanximine = { $chance ->
        [1] Відновлює
        *[other] відновити
    } життєздатність рослини, яка стала нежиттєздатною через мутацію
reagent-effect-guidebook-artifact-unlock = { $chance ->
        [1] Допомагає
        *[other] допомогти
        } розблокувати інопланетний артефакт.
reagent-effect-guidebook-even-health-change = { $chance ->
        [1] { $healsordeals ->
            [heals] Рівномірно лікує
            [deals] Рівномірно завдає шкоди
            *[both] Рівномірно змінює здоров'я на
        }
        *[other] { $healsordeals ->
            [heals] рівномірно лікувати
            [deals] рівномірно завдавати шкоди
            *[both] рівномірно змінювати здоров'я на
        }
    } { $changes }
reagent-effect-guidebook-emote = { $chance ->
        [1] Змусить
        *[other] змусити
    } метаболізатор виконати [bold][color=white]{$emote}[/color][/bold]
reagent-effect-guidebook-artifact-durability-restore = Відновлює {$restored} міцності в активних вузлах інопланетних артефактів.