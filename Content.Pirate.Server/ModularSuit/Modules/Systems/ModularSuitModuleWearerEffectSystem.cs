using Content.Pirate.Shared.ModularSuit;
using Content.Shared.Popups;

namespace Content.Pirate.Server.ModularSuit;

public sealed partial class ModularSuitWearerEffectSystem : EntitySystem
{
    [Dependency] private readonly SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ModularSuitModuleWearerEffectComponent, ModularSuitInstalledEvent>(OnModuleInstalled);
        SubscribeLocalEvent<ModularSuitModuleWearerEffectComponent, ModularSuitRemovedEvent>(OnModuleRemoved);
        SubscribeLocalEvent<ModularSuitModuleWearerEffectComponent, ModularSuitModuleAttemptEvent>(OnAttempt);
        SubscribeLocalEvent<ModularSuitModuleWearerEffectComponent, ModularSuitModuleToggledEvent>(OnModuleToggled);
        SubscribeLocalEvent<ModularSuitModuleWearerEffectComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnAttempt(Entity<ModularSuitModuleWearerEffectComponent> module, ref ModularSuitModuleAttemptEvent args)
    {
        if (args.Cancelled || module.Comp.ConflictMessage is not { } message
            || GetSuitWearer(args.Suit) is not { } wearer || module.Comp.GrantedTo == wearer
            || !HasExistingEffect(wearer, module.Comp))
            return;

        _popup.PopupEntity(Loc.GetString(message), wearer, wearer);
        args.Cancel();
    }

    private void OnModuleInstalled(Entity<ModularSuitModuleWearerEffectComponent> module, ref ModularSuitInstalledEvent args)
    {
        if (TryComp<ModularSuitModuleComponent>(module.Owner, out var moduleComp) && moduleComp.IsActive)
            ApplyEffects(GetSuitWearer(args.Suit), module.Comp);
    }

    private void OnModuleRemoved(Entity<ModularSuitModuleWearerEffectComponent> module, ref ModularSuitRemovedEvent args)
    {
        RemoveEffects(module.Comp);
    }

    private void OnShutdown(Entity<ModularSuitModuleWearerEffectComponent> module, ref ComponentShutdown args)
    {
        RemoveEffects(module.Comp);
    }

    private void OnModuleToggled(Entity<ModularSuitModuleWearerEffectComponent> module, ref ModularSuitModuleToggledEvent args)
    {
        if (args.Activated)
            ApplyEffects(args.Wearer, module.Comp);
        else
            RemoveEffects(module.Comp);
    }

    private bool HasExistingEffect(EntityUid user, ModularSuitModuleWearerEffectComponent component)
    {
        if (component.ActiveComponents == null)
            return false;

        foreach (var (_, entry) in component.ActiveComponents)
        {
            if (EntityManager.HasComponent(user, entry.Component.GetType()))
                return true;
        }

        return false;
    }

    private void ApplyEffects(EntityUid? user, ModularSuitModuleWearerEffectComponent component)
    {
        if (component.GrantedTo == user)
            return;

        RemoveEffects(component);
        if (user is not { } wearer || TerminatingOrDeleted(wearer)
            || component.ActiveComponents == null || HasExistingEffect(wearer, component))
            return;

        // Grant the whole set together. Never attach movement modifiers to someone else's stealth.
        EntityManager.AddComponents(wearer, component.ActiveComponents, removeExisting: false);
        component.GrantedTo = wearer;
        foreach (var (_, entry) in component.ActiveComponents)
        {
            var compType = entry.Component.GetType();
            if (!EntityManager.TryGetComponent(wearer, compType, out var comp))
                continue;

            component.GrantedComponents.Add(comp);
            if (EntityManager.ComponentFactory.GetRegistration(compType).NetID != null)
                Dirty(wearer, comp);
        }
    }

    private void RemoveEffects(ModularSuitModuleWearerEffectComponent component)
    {
        if (component.GrantedTo is not { } wearer)
            return;

        component.GrantedTo = null;
        if (!TerminatingOrDeleted(wearer))
        {
            foreach (var granted in component.GrantedComponents)
            {
                if (EntityManager.TryGetComponent(wearer, granted.GetType(), out var current)
                    && ReferenceEquals(current, granted))
                    EntityManager.RemoveComponent(wearer, granted);
            }

            if (component.ReturnedComponents != null)
                EntityManager.AddComponents(wearer, component.ReturnedComponents, removeExisting: false);
        }
        component.GrantedComponents.Clear();
    }

    // Pirate: the module installer is not necessarily the person wearing the suit.
    private EntityUid? GetSuitWearer(EntityUid suit)
    {
        return TryComp<ModularSuitComponent>(suit, out var suitComp) ? suitComp.Wearer : null;
    }
}
