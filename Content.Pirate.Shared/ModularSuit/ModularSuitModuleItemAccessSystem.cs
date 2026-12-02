using Content.Shared.Interaction;
using Robust.Shared.Containers;

namespace Content.Pirate.Shared.ModularSuit;

// Nested items are two containers deep, so grant access to the suit's wearer.
public sealed class ModularSuitModuleItemAccessSystem : EntitySystem
{
    [Dependency] private SharedContainerSystem _container = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ModularSuitModuleItemComponent, AccessibleOverrideEvent>(OnAccessibleOverride);
    }

    private void OnAccessibleOverride(Entity<ModularSuitModuleItemComponent> ent, ref AccessibleOverrideEvent args)
    {
        if (args.Handled)
            return;

        if (!_container.TryGetContainingContainer((ent.Owner, null, null), out var itemContainer))
            return;

        var module = itemContainer.Owner;
        if (!_container.TryGetContainingContainer((module, null, null), out var moduleContainer))
            return;

        var suit = moduleContainer.Owner;
        if (!HasComp<ModularSuitComponent>(suit)
            || !_container.TryGetContainingContainer((suit, null, null), out var suitContainer)
            || suitContainer.Owner != args.User)
        {
            return;
        }

        args.Handled = true;
        args.Accessible = true;
    }
}
