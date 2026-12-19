// SPDX-License-Identifier: AGPL-3.0-or-later
// Trauma Station 855662c6, adapted to Pirate's connected solution containers.

using Content.Shared._Pirate.Chemistry;
using Content.Shared.Chemistry.Components;
using Content.Shared.Containers;
using Content.Shared.Containers.ItemSlots;
using Robust.Shared.Containers;

namespace Content.Shared.Chemistry.EntitySystems;

public sealed partial class InjectorSystem
{
    [Dependency] private readonly ItemSlotsSystem _vialSlots = default!;

    private void InitializeVialHypospray()
    {
        SubscribeLocalEvent<VialHyposprayComponent, GetConnectedContainerEvent>(OnGetVial);
        SubscribeLocalEvent<VialHyposprayComponent, EntInsertedIntoContainerMessage>(OnVialInserted);
        SubscribeLocalEvent<VialHyposprayComponent, EntRemovedFromContainerMessage>(OnVialRemoved);
    }

    private void OnGetVial(Entity<VialHyposprayComponent> ent, ref GetConnectedContainerEvent args)
    {
        args.ContainerEntity = _vialSlots.GetItemOrNull(ent.Owner, ent.Comp.Slot);
    }

    // InjectorSystem caches the resolved solution. Ejecting or swapping a vial must
    // break that reference even when the old vial is still in the user's hand.
    private void OnVialInserted(Entity<VialHyposprayComponent> ent, ref EntInsertedIntoContainerMessage args)
    {
        if (args.Container.ID == ent.Comp.Slot && TryComp<InjectorComponent>(ent.Owner, out var injector))
            injector.Solution = null;
    }

    private void OnVialRemoved(Entity<VialHyposprayComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID == ent.Comp.Slot && TryComp<InjectorComponent>(ent.Owner, out var injector))
            injector.Solution = null;
    }
}
