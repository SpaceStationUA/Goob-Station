using Content.Pirate.Shared.ModularSuit;
using Robust.Server.GameObjects;

namespace Content.Pirate.Server.ModularSuit;

public sealed partial class ItemUiModuleHandler : ModuleActionHandler
{
    [Dependency] private UserInterfaceSystem _ui = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<ModularSuitActionHolderComponent, OpenItemModuleUiEvent>(OnOpenUi);
    }

    private void OnOpenUi(Entity<ModularSuitActionHolderComponent> ent, ref OpenItemModuleUiEvent args)
    {
        if (args.Handled)
            return;

        if (!TryFindModuleByAction(ent, args.Action, out var moduleEnt))
            return;

        if (!TryComp<ModularSuitModuleComponent>(moduleEnt, out var moduleComp) || !moduleComp.IsActive)
            return;

        if (!TryComp<ModularSuitItemModuleComponent>(moduleEnt, out var itemModule)
            || !Container.TryGetContainer(moduleEnt.Value, itemModule.ContainerId, out var container)
            || container.ContainedEntities.Count == 0)
        {
            return;
        }

        args.Handled = _ui.TryOpenUi(container.ContainedEntities[0], args.Key, args.Performer);
    }
}
