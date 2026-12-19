// SPDX-License-Identifier: AGPL-3.0-or-later
using Content.Shared.Cargo;

namespace Content.Server._Pirate.Cargo;

[ByRefEvent]
public readonly record struct CargoDeliveryEvent(EntityUid Station, CargoOrderData Order, bool Courier);
