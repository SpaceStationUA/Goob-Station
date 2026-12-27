// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.ActionBlocker;
using Content.Shared.Interaction;
using Content.Shared.Kitchen.Components;

namespace Content.Shared.Kitchen.EntitySystems;

public abstract partial class MicrowaveSystem
{
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly ActionBlockerSystem _actionBlocker = default!;

    private bool TryInsertLooseItem(Entity<MicrowaveComponent> microwave, EntityUid user, EntityUid item)
    {
        // Service borgs can drag loose ingredients off a counter.
        var xform = Transform(item);
        if (xform.Anchored || Container.IsEntityInContainer(item) ||
            !_interaction.InRangeAndAccessible(user, (item, xform)) ||
            !_interaction.InRangeAndAccessible(user, microwave.Owner) ||
            !_actionBlocker.CanPickup(user, item))
            return false;

        return Container.Insert(item, microwave.Comp.Storage);
    }
}
