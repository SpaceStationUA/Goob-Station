injury-part = { $symmetry ->
        [Left] { $type ->
            [arm] ліва рука
            [hand] ліва кисть
            [leg] ліва нога
            [foot] ліва ступня
           *[other] ліва частина тіла
        }
        [Right] { $type ->
            [arm] права рука
            [hand] права кисть
            [leg] права нога
            [foot] права ступня
           *[other] права частина тіла
        }
       *[other] { $type ->
            [chest] грудна клітка
            [groin] пах
            [head] голова
            [arm] рука
            [hand] кисть
            [leg] нога
            [foot] ступня
            [tail] хвіст
            [vital] життєво важлива частина тіла
           *[other] частина тіла
        }
    }
artery-pressure-verb = Притиснути артерію ({ $part })
artery-pressure-start = { CAPITALIZE(THE($user)) } сильно притискає рану в { THE($target) } ({ $part }).
dislocation-induced = Ви відчуваєте, як кістка вискакує із суглоба ({ $part })!
dislocation-arm-limp = Ваша рука безсило звисає!
dislocation-hand-disabled = Вивих
dislocation-treat-verb = Вправити суглоб ({ $part })
dislocation-treat-start = { CAPITALIZE(THE($user)) } береться за вивихнуту кінцівку { THE($target) } ({ $part }).
dislocation-treat-success = { CAPITALIZE(THE($target)) } відчуває, як суглоб стає на місце ({ $part })!
dislocation-treat-fail = { CAPITALIZE(THE($target)) } досі має вивих ({ $part }) — суглоб вислизнув!
fracture-strain = У нозі щось скрегоче!
concussion-induced = У голові дзвенить!
collapsed-lung-induced = Ви не можете віддихатися!
splint-nothing = { CAPITALIZE(THE($target)) } не має переломів кінцівок, на які можна накласти шину.
splint-start = { CAPITALIZE(THE($user)) } починає накладати шину на зламану кінцівку { THE($target) } ({ $part }).
splint-success = { CAPITALIZE(THE($target)) } тепер має шину на місці перелому ({ $part }).
plaster-cast-nothing = { CAPITALIZE(THE($target)) } не має переломів кінцівок, які можна загіпсувати.
plaster-cast-start = { CAPITALIZE(THE($user)) } починає гіпсувати зламану кінцівку { THE($target) } ({ $part }).
plaster-cast-success = { CAPITALIZE(THE($target)) } тепер у гіпсі ({ $part }).
rib-wrap-nothing = { CAPITALIZE(THE($target)) } не має переломів ребер чи таза, які потребують фіксації.
rib-wrap-start = { CAPITALIZE(THE($user)) } починає накладати тугу пов’язку на місце перелому в { THE($target) } ({ $part }).
rib-wrap-success = { CAPITALIZE(THE($target)) } тепер має тугу пов’язку на місці перелому ({ $part }).
neck-brace-nothing = { CAPITALIZE(THE($target)) } не має тут переломів, які потребують фіксації.
neck-brace-start = { CAPITALIZE(THE($user)) } починає надягати шийний комір на { THE($target) }.
neck-brace-success = { CAPITALIZE(THE($target)) } тепер носить комір, що фіксує шию.
bone-mended = Ви відчуваєте, що кістка знову міцна ({ $part }).
shrapnel-nothing = { CAPITALIZE(THE($target)) } не має уламків, до яких ви можете дістатися.
shrapnel-start = { CAPITALIZE(THE($user)) } починає витягати уламок із рани в { THE($target) } ({ $part }).
shrapnel-success = З рани в { THE($target) } вдалося витягти уламок ({ $part })!
chest-seal-nothing = { CAPITALIZE(THE($target)) } не має відкритих ран грудної клітки, які треба герметизувати.
chest-seal-start = { CAPITALIZE(THE($user)) } починає накладати герметичну пов’язку на рану в { THE($target) } ({ $part }).
chest-seal-success = { CAPITALIZE(THE($target)) } тепер має герметичну пов’язку на рані ({ $part }).
penlight-eyes-covered = { CAPITALIZE(THE($item)) } заважає оглянути очі.
penlight-pupils-normal = { CAPITALIZE(POSS-ADJ($target)) } зіниці в нормі.
penlight-pupils-uneven = { CAPITALIZE(POSS-ADJ($target)) } зіниці різного розміру.
penlight-pupils-sluggish = { CAPITALIZE(POSS-ADJ($target)) } зіниці ледь реагують на світло.
penlight-pupils-constricted = { CAPITALIZE(POSS-ADJ($target)) } зіниці дуже звужені.
penlight-pupils-dilated = { CAPITALIZE(POSS-ADJ($target)) } зіниці дуже розширені.
penlight-pupils-fixed = { CAPITALIZE(POSS-ADJ($target)) } зіниці зовсім не реагують на світло.
stethoscope-heart-steady = Ви чуєте рівне серцебиття.
stethoscope-heart-fast = Ви чуєте прискорене серцебиття.
stethoscope-heart-weak = Ви чуєте повільне, слабке серцебиття.
stethoscope-heart-racing = Ви чуєте дуже швидке, нерівне серцебиття.
stethoscope-heart-none = Серцебиття не чути.
stethoscope-heart-recovering = Серце б’ється слабо, наче нещодавно зупинялося.
stethoscope-heart-murmur = Шуми в серці вказують на можливе ушкодження.
stethoscope-lung-mild = З одного боку дихання ослаблене.
stethoscope-lung-moderate = В одну з легень майже не надходить повітря.
stethoscope-lung-severe = З одного боку дихання не чути.
blood-scanner-start = { CAPITALIZE(THE($user)) } проколює шкіру { THE($target) } голкою.
blood-scanner-tear = Голка виривається зі шкіри { THE($target) }!
blood-scanner-title = Сканер крові
blood-scanner-no-reading = Немає показників
blood-scanner-level = Об’єм крові — { $level }%
blood-scanner-type = Група крові — { $type }
blood-scanner-low-oxygen = Мало кисню в крові
blood-scanner-chemicals = Хімічні речовини
blood-scanner-no-chemicals = Не виявлено
bandage-applied = Ви накладаєте пов’язку ({ $part }).
bandage-nothing-bleeding = Усі рани, що кровоточать, уже перев’язані.
bandage-soaked-through = Пов’язка в { THE($target) } наскрізь просочується кров’ю і спадає ({ $part })!
