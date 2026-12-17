roles-antag-syndicate-recruiter-name = Вербувальник Синдикату
roles-antag-syndicate-recruiter-objective = Знайдіть перспективних кандидатів і запропонуйте їм роботу в Синдикаті.
role-subtype-recruiter = Вербувальник
recruiter-round-end-agent-name = Вербувальник Синдикату
ghost-role-information-recruiter-name = Вербувальник Синдикату
ghost-role-information-recruiter-description = Синдикат набирає персонал. Влаштуйте співбесіди на станції або відкрийте виїзний офіс на власному шатлі.
ghost-role-information-recruiter-rules = Переконуйте кандидатів добровільно підписати договір власною кров'ю. Ви займаєтеся найманням персоналу. Не вбивайте людей і не влаштовуйте диверсій. Підпис не надає новобранцеві статусу антагоніста.
recruiter-role-briefing = Візьміть свою ручку в активну руку, щоб прив'язати її до себе. Дайте кандидатові договір і ручку. Він має активувати ручку й підписати документ. За перший підпис кандидат отримає п'ять жетонів. Поверніть собі ручку! Якщо кандидат передумав, активуйте заповнену ручку, щоб очистити її.
objective-recruiting-title = Залучіть новобранців до Синдикату ({ $count }).
objective-keep-pen-safe-title = Збережіть свою ручку.
objective-keep-pen-safe-description = Ваша ручка зберігає сліди ДНК новобранців. Тримайте її при собі.
steal-target-groups-recruiter-pen = ручка вербувальника
ent-RecruiterEscapeObjective = Евакуюйтеся на ЦК.
    .desc = Допоможіть Синдикату провести вступний інструктаж новобранців.
ent-RecruiterRecruitingObjective = Наберіть персонал.
    .desc = Проведіть співбесіди. Нехай кандидати підпишуть договір власною кров'ю за допомогою вашої ручки.
ent-RecruiterKeepPenObjective = Збережіть свою ручку.
ent-SyndicateRecruiter = Шатл вербувальника Синдикату
ent-MindRoleRecruiter = Вербувальник Синдикату
    .desc = { ent-BaseMindRole.desc }
ent-SpawnPointGhostRecruiter = точка появи вербувальника Синдикату

recruiter-pen-bound = Ви клацаєте своєю ручкою. Тепер вона прив'язана до вас.
recruiter-pen-cleared = Ви очистили ручку. Вона готова до наступної співбесіди.
recruiter-pen-locked = Кнопка не піддається. Спершу ручку має взяти вербувальник.
recruiter-pen-forbidden = Щось заважає вам укласти цей договір.
recruiter-pen-duplicate = Ви вже підписали договір із цим вербувальником.
recruiter-pen-prick-full = Ручку вже заправлено. Підписатися може лише той, чия кров усередині.
recruiter-pen-pricked = Ручка наповнилася вашою кров’ю. Ваш перший підпис цією ручкою на будь-якому документі зарахується як згода на вербування.
recruiter-pen-no-blood = Для заправлення ручки бракує крові.
recruiter-pen-empty = Щоб підписатися власною кров'ю, спершу активуйте порожню ручку в руці.
recruiter-pen-reward = Договір підписано. Ви отримали п'ять жетонів! Поверніть ручку вербувальнику. Ваша роль і правила гри залишилися незмінними.
ent-PenRecruiter = ручка вербувальника
    .desc = Зловісна ручка, яка замість чорнила використовує кров того, хто підписує документ.
ent-PaperRecruiterContract = трудовий договір із Синдикатом
    .desc = { ent-Paper.desc }
paper-recruiter-contract = [head=2]Трудовий договір[/head]
    Я добровільно погоджуюся вступити на службу до Синдикату після завершення поточної зміни. Я зобов'язуюся пройти вступний інструктаж і зберігати в таємниці умови наймання.

    За підписання цього договору мені належить одноразова винагорода в розмірі п'яти жетонів. Для підпису використовую власну кров.

    Підпис кандидата ____________________
ent-PaperRecruiterUplink = інструкція до аплінка в портфелі
    .desc = { ent-Paper.desc }
paper-briefcase-uplink-instructions = [head=2]Пам'ятка вербувальнику[/head]
    Відімкніть портфель за допомогою посвідчення. У контекстному меню відкрийте крамницю. Початковий баланс — 50 жетонів. Беріть сувеніри, форму й подарунки для кандидатів.

    Спочатку самі візьміть ручку в активну руку. Скористайтеся бланком із портфеля або складіть власний договір. Передайте його кандидатові разом із ручкою. Кандидат активує ручку в руці, а потім вибирає дію «Підписати» на договорі. Ручка зараховує лише перший підпис кожного новобранця незалежно від бланка.

    Обмінюйте видані новобранцям жетони на товари з портфеля. Заберіть ручку після кожної співбесіди.
ent-RecruiterIDCard = посвідчення вербувальника
    .desc = { ent-IDCardStandard.desc }
ent-RecruiterPDA = КПК вербувальника
    .desc = { ent-PassengerPDA.desc }
ent-ClothingHeadsetGreySyndicate = гарнітура вербувальника
    .desc = { ent-ClothingHeadset.desc }
ent-CybersunBriefcase = портфель «Кіберсан»
    .desc = Як звичайний коричневий портфель, тільки чорний.
ent-RecruiterBriefcase = портфель вербувальника
    .desc = Портфель «Кіберсан» із документами для співбесід і прихованим аплінком.
    .suffix = Аплінк, 50 жетонів
ent-ToyFigurineRecruiter = фігурка юриста «Кіберсан»
    .desc = Цей маленький юрист чомусь не викликає довіри.
store-recruiter-name-uplink = Крамниця вербувальника
store-category-recruiter-junk = Сувеніри
store-category-recruiter-uniforms = Уніформа
store-category-recruiter-treasure = Цінні подарунки
store-currency-display-treatcoin = Жетони
stack-treatcoin = жетон
ent-TreatCoin = жетон Синдикату
    .desc = Дешевий пластиковий жетон з літерою «Т». А ви на що сподівалися?
    .suffix = 20 жетонів
ent-TreatCoin1 = жетон Синдикату
    .desc = { ent-TreatCoin.desc }
    .suffix = 1 жетон
ent-TreatCoin5 = жетони Синдикату
    .desc = { ent-TreatCoin.desc }
    .suffix = 5 жетонів
ent-TreatCoin10 = жетони Синдикату
    .desc = { ent-TreatCoin.desc }
    .suffix = 10 жетонів
ent-DrinkCanPackBloodRed = упаковка криваво-червоного напою
    .desc = Шість банок фірмового напою Синдикату.
ent-LunchboxSyndicate = ланчбокс Синдикату
    .desc = Усе для обіду в дорозі.
ent-LunchboxRecruiterMaid = ланчбокс із формою тактичної покоївки
    .desc = Усередині сховано сукню, рукавички й обруч.
ent-BoxSyndicateFigurines = коробка фігурок Синдикату
    .desc = Колекція мініатюрних співробітників Синдикату.
recruiter-random-donk-name = Коробка донк-покетів
recruiter-random-donk-desc = Яка начинка трапиться цього разу?

ent-ClothingUniformCybersunAttorney = костюм юриста «Кіберсан»
    .desc = Піджак і водолазка згодяться й бухгалтерові. Навіть запасний ґудзик є!
ent-ClothingOuterCybersunOvercoat = пальто «Кіберсан»
    .desc = Важке чорне пальто з пурпуровим і золотим оздобленням. Пахне старовиною.
ent-ClothingUniformCybersunRND = водолазка науковця «Кіберсан»
    .desc = Ще одна водолазка. А чого ви чекали?
ent-ClothingUniformCybersunCasual = повсякденний комбінезон «Кіберсан»
    .desc = У нього вшили стільки незрозумілих пристроїв, що вдягати трохи страшно.
ent-ClothingUniformCybersunHazard = сигнальний комбінезон «Кіберсан»
    .desc = Достатньо яскравий, щоб вас не збили, і достатньо темний, щоб не впадати в око.
ent-ClothingHeadHatSurgcapCybersun = хірургічна шапочка «Кіберсан»
    .desc = Такі шапочки носять працівники біотехнологічного відділу «Кіберсан».
ent-UniformScrubsColorCybersun = хірургічна форма «Кіберсан»
    .desc = Офіційна уніформа біотехнологічного відділу «Кіберсан».
ent-ClothingOuterCoatCybersunWindbreaker = вітрівка «Кіберсан»
    .desc = Вітрівка парамедика з міцного балістичного волокна з емблемою медичного відділу «Кіберсан».
ent-ClothingMaskInterdyneChemistry = протигаз «Інтердайн»
    .desc = Закриває обличчя та під'єднується до джерела повітря.
ent-ClothingEyesGlassesChemicalInterdyne = окуляри хімічного аналізу «Інтердайн»
    .desc = Лінзи не забруднюються. Убудований дисплей показує медичні дані.
ent-ClothingOuterInterdyneChemistrySuit = захисний костюм хіміка «Інтердайн»
    .desc = Міцний і бездоганно чистий костюм захищає від бризок хімікатів.
ent-ClothingHeadHatInterdyneChemistryHood = каптур хіміка «Інтердайн»
    .desc = Завершальний штрих до образу професійного хіміка.
ent-ClothingUniformInterdyneChemist = форма хіміка «Інтердайн»
    .desc = Бездоганна уніформа — ознака доброго хіміка.
ent-BriefcaseRecruiterLawyerkit = портфель із комплектом юриста «Кіберсан»
    .desc = Усе необхідне, щоб мати переконливий вигляд у суді.
ent-BriefcaseRecruiterSurgeonKit = портфель із комплектом хірурга «Кіберсан»
    .desc = Форма, шапочка, вітрівка й баф для фахівця з біотехнологій.
ent-ClothingBackpackDuffelRecruiterInterdyne = речовий мішок хіміка «Інтердайн»
    .desc = Повний комплект одягу й засобів захисту для хіміка.
