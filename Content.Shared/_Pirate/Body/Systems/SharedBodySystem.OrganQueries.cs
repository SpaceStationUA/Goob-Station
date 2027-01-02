// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Concurrent;
using Content.Shared.Body.Organ;
using Content.Shared.Body.Part;
using Robust.Shared.Containers;

namespace Content.Shared.Body.Systems;

public abstract partial class SharedBodySystem
{
    // Cache slot names only. Always resolve the current contents after a transplant or amputation.
    private readonly ConcurrentDictionary<string, string> _partContainerIds = new();
    private readonly ConcurrentDictionary<string, string> _organContainerIds = new();

    private string PartContainerId(string slotId) =>
        _partContainerIds.GetOrAdd(slotId, static id => GetPartSlotContainerId(id));

    private string OrganContainerId(string slotId) =>
        _organContainerIds.GetOrAdd(slotId, static id => GetOrganContainerId(id));

    // The list API consumes all results immediately. Visit organs before the children as in GetBodyOrgans.
    private void CollectBodyOrgans<T>(
        Entity<BodyPartComponent> part,
        EntityQuery<T> query,
        List<Entity<T, OrganComponent>> result) where T : IComponent
    {
        if (part.Comp.Organs.Count == 0 && part.Comp.Children.Count == 0)
            return;

        if (!TryComp<ContainerManagerComponent>(part, out var manager))
            return;

        foreach (var slot in part.Comp.Organs.Keys)
        {
            if (!Containers.TryGetContainer(part, OrganContainerId(slot), out var container, manager))
                continue;

            var contents = container.ContainedEntities;
            for (var i = 0; i < contents.Count; i++)
            {
                var uid = contents[i];
                if (query.TryGetComponent(uid, out var component) && TryComp<OrganComponent>(uid, out var organ))
                    result.Add((uid, component, organ));
            }
        }

        foreach (var slot in part.Comp.Children.Keys)
        {
            if (!Containers.TryGetContainer(part, PartContainerId(slot), out var container, manager))
                continue;

            var contents = container.ContainedEntities;
            for (var i = 0; i < contents.Count; i++)
            {
                var uid = contents[i];
                if (TryComp<BodyPartComponent>(uid, out var child))
                    CollectBodyOrgans((uid, child), query, result);
            }
        }
    }
}
