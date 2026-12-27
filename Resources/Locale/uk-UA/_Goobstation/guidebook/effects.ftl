entity-effect-guidebook-modify-disgust = { $chance ->
        [1] { $deltasign ->
                [1] Збільшує
                *[-1] Зменшує
            }
        *[other]
            { $deltasign ->
                [1] збільшити
                *[-1] зменшити
            }
    } рівень огиди на { $amount }