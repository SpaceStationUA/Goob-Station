// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Cargo.Prototypes;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Cargo;

[Serializable, NetSerializable]
public sealed class PersonalCargoOrderMessage(ProtoId<CargoProductPrototype> product, int quotedPrice) : BoundUserInterfaceMessage
{
    public readonly ProtoId<CargoProductPrototype> Product = product;
    public readonly int QuotedPrice = quotedPrice;

    // Pirate's general market also carries restricted products. Opt in individual supplies.
    public static bool IsAvailable(CargoProductPrototype item) =>
        item.Cost > 0 && item.Cooldown == 0 && item.ID is
            "FoodPizza" or "FoodCook" or "FoodDinnerware" or "FoodBarSupply" or "FoodCookGetmore" or
            "FoodSoftdrinks" or "FoodIceCream" or "FoodSnowcone" or "FunInstrumentsVariety" or
            "FunArtSupplies" or "FunParty" or "FunPlushies" or "FunBoardGames" or "FunToyBox" or
            "FunDartsSet" or "PianoInstrument" or "FunPlants" or "ServiceLightsHoliday" or "ServiceLightsColorful";
}
