// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.EntityEffects.Effects.Botany.PlantAttributes;

namespace Content.Shared._Pirate.Botany;

public sealed partial class PlantAdjustYield : BasePlantAdjustAttribute<PlantAdjustYield>
{
    public override string GuidebookAttributeName { get; set; } = "plant-attribute-yield";
}
