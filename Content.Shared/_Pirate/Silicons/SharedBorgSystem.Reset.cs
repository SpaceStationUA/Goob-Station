// SPDX-FileCopyrightText: 2026 Starlight contributors
// SPDX-License-Identifier: MIT

using Content.Shared.Silicons.Borgs.Components;
using Content.Shared.Storage;

namespace Content.Shared.Silicons.Borgs;

public abstract partial class SharedBorgSystem
{
    private static bool IsDroppableHand(BorgHand hand) =>
        hand.ForceRemovable || hand.Hand.Whitelist != null || hand.Hand.Blacklist != null;

    /// <summary>
    /// Uninstall before deletion to clean up actions and hands. Return loose items, including
    /// supplies the player put into stowed hands, instead of deleting them with the module.
    /// </summary>
    public void RemoveChassisModules(Entity<BorgChassisComponent> borg)
    {
        var destination = Transform(borg.Owner).Coordinates;
        foreach (var module in new List<EntityUid>(borg.Comp.ModuleContainer.ContainedEntities))
        {
            _container.Remove(module, borg.Comp.ModuleContainer);
            if (TryComp<ItemBorgModuleComponent>(module, out var items) &&
                _container.TryGetContainer(module, items.HoldingContainer, out var container))
            {
                for (var i = 0; i < items.Hands.Count; i++)
                {
                    if (!items.StoredItems.TryGetValue($"{GetNetEntity(module)}-hand-{i}", out var item) ||
                        !container.Contains(item))
                        continue;

                    if (IsDroppableHand(items.Hands[i]))
                        _container.Remove(item, container, destination: destination);
                    else if (TryComp<StorageComponent>(item, out var storage))
                        _container.EmptyContainer(storage.Container, destination: destination);
                }
            }

            QueueDel(module);
        }
    }
}
