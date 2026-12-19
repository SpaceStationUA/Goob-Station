// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Research.Components;
using Content.Shared.Research.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Shared.Research.Systems;

public sealed partial class BlueprintSystem
{
    public EntityUid? GetSingleUseBlueprint(EntityUid machine, ProtoId<LatheRecipePrototype> recipe)
    {
        if (!TryComp<BlueprintReceiverComponent>(machine, out var receiver) ||
            !_container.TryGetContainer(machine, receiver.ContainerId, out var container))
            return null;

        foreach (var item in container.ContainedEntities)
        {
            if (TryComp<BlueprintComponent>(item, out var blueprint) &&
                blueprint.SingleUse &&
                blueprint.ProvidedRecipes.Contains(recipe))
                return item;
        }

        return null;
    }
}
