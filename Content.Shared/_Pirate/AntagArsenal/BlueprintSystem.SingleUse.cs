// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Research.Components;
using Content.Shared.Research.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Shared.Research.Systems;

public sealed partial class BlueprintSystem
{
    /// <summary>
    /// The server has already validated the recipe and materials. A second
    /// request, even in the same tick, must no longer see this blueprint.
    /// </summary>
    public bool TryConsumeSingleUse(EntityUid machine, ProtoId<LatheRecipePrototype> recipe, int quantity)
    {
        if (!TryComp<BlueprintReceiverComponent>(machine, out var receiver))
            return true;

        var container = _container.GetContainer(machine, receiver.ContainerId);
        foreach (var item in container.ContainedEntities)
        {
            if (!TryComp<BlueprintComponent>(item, out var blueprint)
                || !blueprint.SingleUse
                || !blueprint.ProvidedRecipes.Contains(recipe))
                continue;

            if (quantity != 1)
                return false;

            Del(item);
            return true;
        }

        return true;
    }
}
