interaction-LookAt-name = Втупитися
interaction-LookAt-description = Втупіться в порожнечу й побачте, як вона дивиться на вас у відповідь.
interaction-LookAt-success-self-popup = Ви втуплюєтеся в {THE($target)}.
interaction-LookAt-success-target-popup = Ви відчуваєте, як {THE($user)} витріщається на вас...
interaction-LookAt-success-others-popup = {THE($user)} витріщається на {THE($target)}.
interaction-Hug-name = Обійняти
interaction-Hug-description = Одні обійми на день відганяють психологічні жахи, яких вам не збагнути.
interaction-Hug-success-self-popup = Ви обіймаєте {THE($target)}.
interaction-Hug-success-target-popup = {THE($user)} обіймає вас.
interaction-Hug-success-others-popup = {THE($user)} обіймає {THE($target)}.
interaction-Pet-name = Погладити
interaction-Pet-description = Погладьте свого колегу, щоб зняти стрес.
interaction-Pet-success-self-popup = Ви гладите {THE($target)} по {POSS-ADJ($target)} голові.
interaction-Pet-success-target-popup = {THE($user)} гладить вас по голові.
interaction-Pet-success-others-popup = {THE($user)} гладить {THE($target)}.
interaction-KnockOn-name = Постукати
interaction-KnockOn-description = Постукайте по цілі, щоб привернути увагу.
interaction-KnockOn-success-self-popup = Ви стукаєте по {THE($target)}.
interaction-KnockOn-success-target-popup = {THE($user)} стукає по вас.
interaction-KnockOn-success-others-popup = {THE($user)} стукає по {THE($target)}.
interaction-Rattle-name = Потрусити
interaction-Rattle-success-self-popup = Ви струшуєте {THE($target)}.
interaction-Rattle-success-target-popup = {THE($user)} струшує вас.
interaction-Rattle-success-others-popup = {THE($user)} трусить {THE($target)}.
interaction-WaveAt-name = Помахати
interaction-WaveAt-description = Помахайте цілі. Якщо ви тримаєте предмет, ви помахаєте ним.
interaction-WaveAt-success-self-popup = Ви махаєте {$hasUsed ->
    [false] у бік {THE($target)}.
    *[true] своїм {$used} у бік {THE($target)}.
}
interaction-WaveAt-success-target-popup = {THE($user)} махає {$hasUsed ->
    [false] вам.
    *[true] {POSS-PRONOUN($user)} {$used} вам.
}
interaction-WaveAt-success-others-popup = {THE($user)} махає {$hasUsed ->
    [false] у бік {THE($target)}.
    *[true] {POSS-PRONOUN($user)} {$used} у бік {THE($target)}.
}