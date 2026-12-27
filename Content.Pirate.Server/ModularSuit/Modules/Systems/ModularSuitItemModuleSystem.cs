using Content.Shared.Hands;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Components;
using Content.Shared.Item.ItemToggle;
using Content.Pirate.Shared.ModularSuit;
using Robust.Shared.Containers;

namespace Content.Pirate.Server.ModularSuit;

public sealed partial class ModularSuitItemModuleSystem : EntitySystem
{
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private ItemToggleSystem _toggle = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ModularSuitItemModuleComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<ModularSuitItemModuleComponent, EntityTerminatingEvent>(OnTerminating);
        SubscribeLocalEvent<ModularSuitItemModuleComponent, ModularSuitInstalledEvent>(OnModuleInstalled);
        SubscribeLocalEvent<ModularSuitItemModuleComponent, ModularSuitRemovedEvent>(OnModuleRemoved);
        SubscribeLocalEvent<ModularSuitItemModuleComponent, ModularSuitModuleToggledEvent>(OnModuleToggled);
    }

    private void OnMapInit(Entity<ModularSuitItemModuleComponent> ent, ref MapInitEvent args)
    {
        _container.EnsureContainer<ContainerSlot>(ent.Owner, ent.Comp.ContainerId);

        var item = Spawn(ent.Comp.ItemPrototype, Transform(ent.Owner).Coordinates);
        if (!_container.Insert(item, _container.GetContainer(ent.Owner, ent.Comp.ContainerId)))
        {
            QueueDel(item);
            return;
        }
        else
        {
            EnsureComp<ModularSuitModuleItemComponent>(item);

            var ev = new ModularSuitModuleItemCreatedEvent(ent.Owner);
            RaiseLocalEvent(item, ref ev);
        }
    }

    private void OnTerminating(Entity<ModularSuitItemModuleComponent> ent, ref EntityTerminatingEvent args)
    {
        if (!_container.TryGetContainer(ent.Owner, ent.Comp.ContainerId, out var container))
            return;

        foreach (var item in container.ContainedEntities)
            QueueDel(item);
    }

    private void OnModuleInstalled(Entity<ModularSuitItemModuleComponent> module, ref ModularSuitInstalledEvent args)
    {
        if (TryComp<ModularSuitModuleComponent>(module.Owner, out var moduleComp) && moduleComp.IsActive)
            TryAddHand(args.Suit, module);
    }

    private void OnModuleRemoved(Entity<ModularSuitItemModuleComponent> module, ref ModularSuitRemovedEvent args)
    {
        TryRemoveHand(args.Suit, module);
    }

    private void OnModuleToggled(Entity<ModularSuitItemModuleComponent> module, ref ModularSuitModuleToggledEvent args)
    {
        if (args.Activated)
        {
            TryAddHand(args.Suit, module);
        }
        else
        {
            TryRemoveHand(args.Suit, module);
        }
    }

    private void TryAddHand(EntityUid suit, Entity<ModularSuitItemModuleComponent> module)
    {
        if (string.IsNullOrEmpty(module.Comp.HandId))
            return;

        if (!TryComp<ModularSuitComponent>(suit, out var suitComp) || suitComp.Wearer == null)
            return;

        var wearer = suitComp.Wearer.Value;
        if (!HasComp<HandsComponent>(wearer))
            return;

        var container = _container.GetContainer(module.Owner, module.Comp.ContainerId);
        if (container.ContainedEntities.Count == 0)
            return;

        var item = container.ContainedEntities[0];
        _hands.AddHand(wearer, module.Comp.HandId, HandLocation.Middle);

        module.Comp.HandItem = item;
        _hands.TryForcePickup(wearer, item, module.Comp.HandId, false, false);
        EnsureComp<UnremoveableComponent>(item);
    }

    private void TryRemoveHand(EntityUid suit, Entity<ModularSuitItemModuleComponent> module)
    {
        if (string.IsNullOrEmpty(module.Comp.HandId))
            return;

        if (!TryComp<ModularSuitComponent>(suit, out var suitComp) || suitComp.Wearer == null)
            return;

        var wearer = suitComp.Wearer.Value;
        if (module.Comp.HandItem != null)
        {
            var item = module.Comp.HandItem.Value;

            _toggle.TryDeactivate(item);
            RemComp<UnremoveableComponent>(item);
            RaiseLocalEvent(item, new HandDeselectedEvent(suitComp.Wearer.Value));
            if (TerminatingOrDeleted(module.Owner))
                QueueDel(item);
            else
                _container.Insert(item, _container.GetContainer(module.Owner, module.Comp.ContainerId));

            module.Comp.HandItem = null;
        }

        _hands.RemoveHand(wearer, module.Comp.HandId);
    }
}
