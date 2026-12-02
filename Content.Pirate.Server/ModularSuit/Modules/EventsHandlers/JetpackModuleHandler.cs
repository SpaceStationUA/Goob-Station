using System.Diagnostics.CodeAnalysis;
using Content.Pirate.Shared.ModularSuit;
using Content.Shared.Actions;
using Content.Shared.Gravity;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Standing;

namespace Content.Pirate.Server.ModularSuit;

public sealed partial class JetpackModuleHandler : ModuleActionHandler
{
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedJetpackSystem _jetpack = default!;
    [Dependency] private StandingStateSystem _standing = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<ModularSuitActionHolderComponent, ToggleJetpackModuleEvent>(OnToggleJetpack);

        SubscribeLocalEvent<ModularSuitJetpackModuleComponent, ModularSuitModuleToggledEvent>(OnModuleToggled);
        SubscribeLocalEvent<ModularSuitJetpackModuleComponent, ModularSuitRemovedEvent>(OnModuleRemoved);

        SubscribeLocalEvent<ActiveJetpackComponent, ComponentStartup>(OnJetpackStarted);
        SubscribeLocalEvent<ActiveJetpackComponent, ComponentShutdown>(OnJetpackStopped);
    }

    private void OnToggleJetpack(Entity<ModularSuitActionHolderComponent> ent, ref ToggleJetpackModuleEvent args)
    {
        if (args.Handled)
            return;

        if (!TryFindModuleByAction(ent, args.Action, out var moduleEnt))
            return;

        if (!TryComp<ModularSuitModuleComponent>(moduleEnt, out var moduleComp) || !moduleComp.IsActive)
            return;

        if (!TryGetJetpack(moduleEnt.Value, out var item, out var jetpack))
            return;

        var user = args.Performer;
        args.Handled = true;

        if (HasComp<ActiveJetpackComponent>(item))
        {
            _jetpack.SetEnabled(item.Value, jetpack, false, jetpack.JetpackUser ?? user);
            return;
        }

        if (Transform(user).GridUid is { } grid && HasComp<GravityComponent>(grid))
        {
            Popup.PopupEntity(Loc.GetString("jetpack-no-station"), user, user);
            return;
        }

        if (_standing.IsDown(user))
        {
            Popup.PopupEntity(Loc.GetString("jetpack-is-down"), user, user);
            return;
        }

        _jetpack.SetEnabled(item.Value, jetpack, true, user);
    }

    private void OnModuleToggled(Entity<ModularSuitJetpackModuleComponent> module, ref ModularSuitModuleToggledEvent args)
    {
        if (!args.Activated)
            DisableJetpack(module, args.Wearer);
    }

    private void OnModuleRemoved(Entity<ModularSuitJetpackModuleComponent> module, ref ModularSuitRemovedEvent args)
    {
        DisableJetpack(module, args.User);
    }

    private void DisableJetpack(Entity<ModularSuitJetpackModuleComponent> module, EntityUid? fallbackUser)
    {
        if (!TryGetJetpack(module, out var item, out var jetpack) || !HasComp<ActiveJetpackComponent>(item))
            return;

        var user = jetpack.JetpackUser ?? fallbackUser;
        if (user == null)
            return;

        _jetpack.SetEnabled(item.Value, jetpack, false, user);
    }

    private bool TryGetJetpack(EntityUid module, [NotNullWhen(true)] out EntityUid? item, [NotNullWhen(true)] out JetpackComponent? jetpack)
    {
        item = null;
        jetpack = null;

        if (!TryComp<ModularSuitItemModuleComponent>(module, out var itemModule)
            || !Container.TryGetContainer(module, itemModule.ContainerId, out var container)
            || container.ContainedEntities.Count == 0)
        {
            return false;
        }

        item = container.ContainedEntities[0];
        return TryComp(item, out jetpack);
    }

    // Jetpacks can shut down without a module action (gravity or falling).
    private void OnJetpackStarted(Entity<ActiveJetpackComponent> ent, ref ComponentStartup args)
    {
        SetActionToggled(ent, true);
    }

    private void OnJetpackStopped(Entity<ActiveJetpackComponent> ent, ref ComponentShutdown args)
    {
        if (!Terminating(ent))
            SetActionToggled(ent, false);
    }

    private void SetActionToggled(EntityUid item, bool toggled)
    {
        if (!Container.TryGetContainingContainer((item, null, null), out var itemContainer)
            || !TryComp<ModularSuitActionModuleComponent>(itemContainer.Owner, out var actionModule)
            || !Container.TryGetContainingContainer((itemContainer.Owner, null, null), out var moduleContainer)
            || !TryComp<ModularSuitActionHolderComponent>(moduleContainer.Owner, out var holder)
            || !holder.ModuleActions.TryGetValue(actionModule.Action, out var action))
        {
            return;
        }

        _actions.SetToggled(action, toggled);
    }
}
