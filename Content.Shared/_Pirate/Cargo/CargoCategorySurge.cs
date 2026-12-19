// SPDX-License-Identifier: AGPL-3.0-only
// Pirate: compact price data for ADT #3616, shared by the catalogue and server.

using Content.Shared.Cargo.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Cargo;

[Serializable, NetSerializable]
public sealed class CargoCategorySurge(string[] categories, int percent)
{
    public readonly string[] Categories = categories;
    public readonly int Percent = percent;

    public int UnitPrice(CargoProductPrototype product)
    {
        if (product.Group != "market" || product.Cost <= 0 || Array.IndexOf(Categories, product.Category) < 0)
            return product.Cost;

        // Pirate orders store an integer unit price, including when the quantity is capped at approval.
        return (int) Math.Clamp(Math.Round(product.Cost * (100d + Percent) / 100d), 1, int.MaxValue);
    }
}
