# SPDX-FileCopyrightText: 2024 IProduceWidgets <107586145+IProduceWidgets@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <28298836+Aidenkrz@users.noreply.github.com>
# SPDX-FileCopyrightText: 2025 Aiden <aiden@djkraz.com>
#
# SPDX-License-Identifier: AGPL-3.0-or-later

# FTLdiskburner
cmd-ftldisk-desc = Створює диск із FTL-координатами для перельоту на карту, де перебуває сутність із вказаним EntityID.
cmd-ftldisk-help = ftldisk [EntityID]
cmd-ftldisk-no-transform = Сутність {$destination} не має компонента Transform!
cmd-ftldisk-no-map = Сутність {$destination} не має карти!
cmd-ftldisk-no-map-comp = Сутність {$destination} перебуває на карті {$map} без компонента карти.
cmd-ftldisk-map-not-init = Карту {$map}, де перебуває сутність {$destination}, не ініціалізовано! Переконайтеся, що це безпечно, і ініціалізуйте карту, інакше гравці застрягнуть на місці.
cmd-ftldisk-map-paused = Карту {$map}, де перебуває сутність {$destination}, призупинено! Спочатку зніміть карту з паузи, інакше гравці застрягнуть на місці.
cmd-ftldisk-planet = Сутність {$destination} перебуває на карті планети {$map}. Для перельоту потрібна точка FTL. Можливо, вона вже існує.
cmd-ftldisk-already-dest-not-enabled = Сутність {$destination} перебуває на карті {$map}, де компонент FTLDestinationComponent вимкнено. З міркувань безпеки його потрібно ввімкнути вручну.
cmd-ftldisk-requires-ftl-point = Для перельоту на карту {$map}, де перебуває сутність {$destination}, потрібна точка FTL. Можливо, вона вже існує.
cmd-ftldisk-hint = Мережевий ID карти