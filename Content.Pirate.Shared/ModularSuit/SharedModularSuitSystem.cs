using System.Linq;
using Content.Goobstation.Shared.ModSuits;
using Content.Shared.Actions;
using Content.Shared.Clothing;
using Content.Shared.Clothing.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Interaction.Components;
using Content.Shared.Inventory.Events;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Movement.Systems;
using Content.Shared.Mobs;
using Content.Shared.Popups;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Timing;

namespace Content.Pirate.Shared.ModularSuit;

public abstract partial class SharedModularSuitSystem : EntitySystem
{
    [Dependency] protected IGameTiming GameTiming = default!;
    [Dependency] protected InventorySystem Inventory = default!;
    [Dependency] protected ItemToggleSystem Toggle = default!;
    [Dependency] protected SharedContainerSystem Container = default!;
    [Dependency] protected SharedPopupSystem Popup = default!;
    [Dependency] private ActionContainerSystem _actionContainer = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SlotBlockSystem _slotBlock = default!;
    [Dependency] private MetaDataSystem _metaData = default!;
    [Dependency] private MovementSpeedModifierSystem _speed = default!;

    [Dependency] private SharedUserInterfaceSystem _uiSystem = default!;

    public const string CoreContainer = "suit_core";
    public const string PartContainer = "suit_part";
    public const string ModuleContainer = "suit_module";
    public const string HiddenClothingContainer = "suit_hidden";

    public override void Initialize()
    {
        SubscribeLocalEvent<ModularSuitComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<ModularSuitComponent, GetItemActionsEvent>(OnGetItemActions);
        SubscribeLocalEvent<ModularSuitComponent, ToggleDeploySuitActionEvent>(OnToggleDeploy);
        SubscribeLocalEvent<ModularSuitComponent, ToggleActivateSuitActionEvent>(OnToggleActivateAction);
        SubscribeLocalEvent<ModularSuitComponent, ToggleSuitUiActionEvent>(OnToggleUi);

        SubscribeLocalEvent<ModularSuitComponent, ClothingGotEquippedEvent>(OnEquipped);
        SubscribeLocalEvent<ModularSuitComponent, GotUnequippedEvent>(OnUnequipped);
        SubscribeLocalEvent<ModularSuitHiddenClothingComponent, EntRemovedFromContainerMessage>(OnHiddenClothingRemoved);
        SubscribeLocalEvent<ModularSuitCarrierComponent, MobStateChangedEvent>(OnWearerMobStateChanged);

        SubscribeLocalEvent<ModularSuitPartComponent, BeingEquippedAttemptEvent>(OnPartEquippedAttempt);
        SubscribeLocalEvent<ModularSuitPartComponent, GotUnequippedEvent>(OnPartUnequipped);

        SubscribeLocalEvent<ModularSuitModuleComponent, MapInitEvent>(OnModuleInit);
    }

    private void OnMapInit(Entity<ModularSuitComponent> ent, ref MapInitEvent args)
    {
        _actionContainer.EnsureAction(ent, ref ent.Comp.ToggleDeployActionEntity, ent.Comp.ToggleDeployAction);
        _actionContainer.EnsureAction(ent, ref ent.Comp.ToggleActivateActionEntity, ent.Comp.ToggleActivateAction);
        _actionContainer.EnsureAction(ent, ref ent.Comp.ToggleUiActionEntity, ent.Comp.ToggleUiAction);
        SyncDeployAction(ent);
        SyncActivateAction(ent);

        ent.Comp.NextUpdate = GameTiming.CurTime + ent.Comp.UpdateInterval;
    }

    private void OnGetItemActions(Entity<ModularSuitComponent> ent, ref GetItemActionsEvent args)
    {
        if (args.InHands)
            return;

        args.AddAction(ref ent.Comp.ToggleDeployActionEntity, ent.Comp.ToggleDeployAction);
        args.AddAction(ref ent.Comp.ToggleActivateActionEntity, ent.Comp.ToggleActivateAction);
        args.AddAction(ref ent.Comp.ToggleUiActionEntity, ent.Comp.ToggleUiAction);
    }

    private void OnToggleDeploy(Entity<ModularSuitComponent> ent, ref ToggleDeploySuitActionEvent args)
    {
        if (args.Handled)
            return;

        if (ent.Comp.Wearer == null)
            return;

        args.Handled = true;
        ToggleDeploy(ent, ent.Comp.Wearer.Value);
    }

    protected void ToggleDeploy(Entity<ModularSuitComponent> ent, EntityUid wearer, EntityUid? actor = null)
    {
        if (!CanAccess(ent, actor ?? wearer))
            return;

        if (!ent.Comp.Deployed)
        {
            DeploySuit(ent, wearer);
            return;
        }

        if (ent.Comp.Active)
        {
            Refuse(ent, actor ?? wearer, "modsuit-retract-blocked-active");
            return;
        }

        UndeploySuit(ent, wearer);
    }

    protected void Refuse(Entity<ModularSuitComponent> ent, EntityUid recipient, LocId reason)
    {
        Popup.PopupEntity(Loc.GetString(reason), ent.Owner, recipient, PopupType.SmallCaution);
        _audioSystem.PlayEntity(ent.Comp.BuzzSound, recipient, recipient);
    }

    public bool CanAccess(Entity<ModularSuitComponent> ent, EntityUid user)
    {
        if (!Container.TryGetContainer(ent, ModuleContainer, out var modules))
            return true;

        var ev = new ModSuitAccessAttemptEvent(user);
        foreach (var module in modules.ContainedEntities)
        {
            RaiseLocalEvent(module, ref ev);
            if (!ev.Cancelled)
                continue;

            Refuse(ent, user, "modsuit-access-denied");
            return false;
        }

        return true;
    }

    private void OnToggleActivateAction(Entity<ModularSuitComponent> ent, ref ToggleActivateSuitActionEvent args)
    {
        if (args.Handled)
            return;

        if (ent.Comp.Wearer == null)
            return;

        args.Handled = true;

        if (!args.Action.Comp.Toggled)
        {
            _actions.SetToggled(args.Action.Owner, true);
            return;
        }

        _actions.SetToggled(args.Action.Owner, false);
        ToggleActive(ent, ent.Comp.Wearer.Value);
    }

    protected virtual void ToggleActive(Entity<ModularSuitComponent> ent, EntityUid user)
    {
    }

    private void SetSealedToWearer(Entity<ModularSuitComponent> ent, bool sealed_)
    {
        if (!sealed_)
        {
            if (ent.Comp.AddedUnremoveable)
            {
                RemComp<UnremoveableComponent>(ent.Owner);
                ent.Comp.AddedUnremoveable = false;
            }

            return;
        }

        if (HasComp<UnremoveableComponent>(ent.Owner))
            return;

        EnsureComp<UnremoveableComponent>(ent.Owner).DeleteOnDrop = false;
        ent.Comp.AddedUnremoveable = true;
    }

    private void SyncDeployAction(Entity<ModularSuitComponent> ent)
    {
        if (ent.Comp.ToggleDeployActionEntity is not { } action)
            return;

        _actions.SetToggled(action, ent.Comp.Deployed);

        var key = ent.Comp.Deployed ? "retract" : "deploy";
        _metaData.SetEntityName(action, Loc.GetString($"modsuit-action-{key}-name"));
        _metaData.SetEntityDescription(action, Loc.GetString($"modsuit-action-{key}-desc"));
    }

    private void SyncActivateAction(Entity<ModularSuitComponent> ent)
    {
        if (ent.Comp.ToggleActivateActionEntity is not { } action)
            return;

        _actions.SetToggled(action, false);

        var key = ent.Comp.Active ? "deactivate" : "activate";
        _metaData.SetEntityName(action, Loc.GetString($"modsuit-action-{key}-name"));
        _metaData.SetEntityDescription(action, Loc.GetString($"modsuit-action-{key}-desc"));
    }

    private void OnToggleUi(Entity<ModularSuitComponent> ent, ref ToggleSuitUiActionEvent args)
    {
        if (args.Handled)
            return;

        ToggleUi(ent, args.Performer);
        args.Handled = true;
    }

    public void ToggleUi(Entity<ModularSuitComponent> ent, EntityUid user)
    {
        if (_uiSystem.IsUiOpen(ent.Owner, ModularSuitUiKey.Key))
        {
            _uiSystem.CloseUi(ent.Owner, ModularSuitUiKey.Key, user);
        }
        else
        {
            _uiSystem.OpenUi(ent.Owner, ModularSuitUiKey.Key, user);
            if (ent.Comp.UiOpenSound != null)
            {
                _audioSystem.PlayEntity(ent.Comp.UiOpenSound, user, user);
            }
        }
    }

    private void OnEquipped(Entity<ModularSuitComponent> ent, ref ClothingGotEquippedEvent args)
    {
        var oldWearer = ent.Comp.Wearer;
        ent.Comp.Wearer = args.Wearer;
        EnsureComp<ModularSuitCarrierComponent>(args.Wearer).CurrentSlot = args.Clothing.InSlot;

        if (ent.Comp.Deployed)
        {
            EquipAllParts(ent, args.Wearer);
        }

        OnUpstreamModuleWearerChanged(ent, oldWearer, args.Wearer);
    }

    private void OnUnequipped(Entity<ModularSuitComponent> ent, ref GotUnequippedEvent args)
    {
        if (ent.Comp.Deployed)
        {
            UndeploySuit(ent, args.Equipee);
        }

        ent.Comp.Wearer = null;
        OnUpstreamModuleWearerChanged(ent, args.Equipee, null);
        RemComp<ModularSuitCarrierComponent>(args.Equipee);
        _uiSystem.CloseUi(ent.Owner, ModularSuitUiKey.Key, args.Equipee);
    }

    private void OnWearerMobStateChanged(Entity<ModularSuitCarrierComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead ||
            ent.Comp.CurrentSlot is not { } slot ||
            !Inventory.TryGetSlotEntity(ent.Owner, slot, out var suitUid) ||
            !TryComp<ModularSuitComponent>(suitUid.Value, out var suit))
        {
            return;
        }

        SetActive((suitUid.Value, suit), false);
    }

    private void DeploySuit(Entity<ModularSuitComponent> ent, EntityUid wearer)
    {
        if (ent.Comp.Deployed)
            return;

        var ev = new ModularSuitDeployAttemptEvent();
        RaiseLocalEvent(ent, ref ev);
        if (ev.Cancelled)
        {
            Popup.PopupEntity(Loc.GetString("modsuit-deploy-blocked"), wearer, wearer);
            return;
        }

        _slotBlock.SetEnabled(ent.Owner, true);
        EquipAllParts(ent, wearer);
        ent.Comp.Deployed = true;
        SyncDeployAction(ent);

        _audioSystem.PlayPvs(ent.Comp.DeploySound, ent.Owner);
        Dirty(ent.Owner, ent.Comp);
        UpdateActions(ent);
    }

    private void UndeploySuit(Entity<ModularSuitComponent> ent, EntityUid wearer)
    {
        if (!ent.Comp.Deployed)
            return;

        if (TryComp<AffectedModuleSpringlockComponent>(wearer, out var springlock) && springlock.Locked)
        {
            Popup.PopupEntity(Loc.GetString("modsuit-undeploy-blocked"), wearer, wearer);
            return;
        }

        if (!TryComp<ModularSuitEquippedComponent>(ent, out var equipped) || equipped.EquippedParts.Count == 0)
        {
            _slotBlock.SetEnabled(ent.Owner, false);
            ent.Comp.Deployed = false;
            SyncDeployAction(ent);
            ent.Comp.Assembled = false;

            Dirty(ent.Owner, ent.Comp);
            UpdateActions(ent);
            return;
        }

        SetActive(ent, false);

        _slotBlock.SetEnabled(ent.Owner, false);
        UnequipAllParts(ent, wearer);
        ent.Comp.Deployed = false;
        ent.Comp.Assembled = false;
        SyncDeployAction(ent);

        _audioSystem.PlayPvs(ent.Comp.DeploySound, ent.Owner);
        Dirty(ent.Owner, ent.Comp);
        UpdateActions(ent);
    }

    private void EquipAllParts(Entity<ModularSuitComponent> suit, EntityUid wearer)
    {
        var partContainer = Container.GetContainer(suit, PartContainer);
        var partsToEquip = new List<EntityUid>(partContainer.ContainedEntities);
        var equippedComp = EnsureComp<ModularSuitEquippedComponent>(suit.Owner);

        foreach (var partUid in partsToEquip)
        {
            if (!HasComp<ModularSuitPartComponent>(partUid))
                continue;

            if (!TryGetSlotFromClothing(partUid, out var slot) || string.IsNullOrEmpty(slot))
                continue;

            var dependents = TakeDependentSlotItems(wearer, slot);
            StoreExistingClothingInSlot(suit, wearer, slot);
            if (Inventory.TryEquip(wearer, partUid, slot, force: true))
            {
                equippedComp.EquippedParts[slot] = partUid;
                var attached = EnsureComp<AttachedModularSuitPartComponent>(partUid);
                attached.Suit = suit;

                Dirty(partUid, attached);
            }

            ReturnDependentSlotItems(wearer, dependents);
        }

        Dirty(suit.Owner, equippedComp);
        _speed.RefreshMovementSpeedModifiers(wearer);
    }

    private void UnequipAllParts(Entity<ModularSuitComponent> suit, EntityUid wearer, ModularSuitEquippedComponent? equippedComp = null)
    {
        if (!Resolve(suit.Owner, ref equippedComp))
            return;

        var partContainer = Container.GetContainer(suit, PartContainer);
        foreach (var (slot, partUid) in equippedComp.EquippedParts.ToList())
        {
            if (Inventory.TryGetSlotEntity(wearer, slot, out var equipped) && equipped == partUid)
            {
                var dependents = TakeDependentSlotItems(wearer, slot);
                if (Inventory.TryUnequip(wearer, slot, out var removedItem, force: true))
                {
                    Container.Insert(removedItem.Value, partContainer);
                    RemComp<AttachedModularSuitPartComponent>(removedItem.Value);

                    RestoreHiddenClothingInSlot(suit, wearer, slot);
                }

                ReturnDependentSlotItems(wearer, dependents);
            }
        }

        equippedComp.EquippedParts.Clear();

        Dirty(suit, equippedComp);
        _speed.RefreshMovementSpeedModifiers(wearer);
    }

    private bool TryGetSlotFromClothing(EntityUid uid, out string? slot)
    {
        slot = string.Empty;
        if (!TryComp<ClothingComponent>(uid, out var clothing))
            return false;

        var flags = clothing.Slots;
        if (flags == SlotFlags.NONE)
            return false;

        slot = flags switch
        {
            SlotFlags.HEAD => "head",
            SlotFlags.EYES => "eyes",
            SlotFlags.EARS => "ears",
            SlotFlags.MASK => "mask",
            SlotFlags.OUTERCLOTHING => "outerClothing",
            SlotFlags.INNERCLOTHING => "jumpsuit",
            SlotFlags.NECK => "neck",
            SlotFlags.BACK => "back",
            SlotFlags.BELT => "belt",
            SlotFlags.GLOVES => "gloves",
            SlotFlags.FEET => "shoes",
            _ => null
        };

        return slot != null;
    }

    private void StoreExistingClothingInSlot(Entity<ModularSuitComponent> suit, EntityUid wearer, string slot)
    {
        if (!Inventory.TryGetSlotEntity(wearer, slot, out var existingItem))
            return;

        if (HasComp<ModularSuitPartComponent>(existingItem))
            return;

        if (TryComp<AttachedClothingComponent>(existingItem, out var attached))
        {
            var parentItem = attached.AttachedUid;
            if (TryComp<ToggleableClothingComponent>(parentItem, out var toggleable))
            {
                if (Inventory.TryUnequip(wearer, slot, out var removedAttached, force: true))
                {
                    if (toggleable.Container != null)
                    {
                        Container.Insert(removedAttached.Value, toggleable.Container);
                    }
                }
            }
            return;
        }

        var hiddenComp = EnsureComp<ModularSuitHiddenClothingComponent>(suit.Owner);
        if (hiddenComp.HiddenItems.ContainsKey(slot))
            return;

        if (!Inventory.TryUnequip(wearer, slot, out var removedItem, force: true))
            return;

        var hiddenContainer = Container.GetContainer(suit.Owner, HiddenClothingContainer);
        if (!Container.Insert(removedItem.Value, hiddenContainer))
        {
            Inventory.TryEquip(wearer, removedItem.Value, slot, force: true);
            return;
        }

        hiddenComp.HiddenItems[slot] = removedItem.Value;
        Dirty(suit.Owner, hiddenComp);
    }

    private void OnHiddenClothingRemoved(Entity<ModularSuitHiddenClothingComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (GameTiming.ApplyingState || args.Container.ID != HiddenClothingContainer)
            return;

        foreach (var (slot, item) in ent.Comp.HiddenItems)
        {
            if (item != args.Entity)
                continue;

            ent.Comp.HiddenItems.Remove(slot);
            Dirty(ent);
            break;
        }
    }

    private void RestoreHiddenClothingInSlot(Entity<ModularSuitComponent> suit, EntityUid wearer, string slot)
    {
        if (!TryComp<ModularSuitHiddenClothingComponent>(suit.Owner, out var hiddenComp))
            return;

        if (!hiddenComp.HiddenItems.TryGetValue(slot, out var itemUid))
            return;

        var hiddenContainer = Container.GetContainer(suit.Owner, HiddenClothingContainer);
        if (!hiddenContainer.Contains(itemUid))
        {
            hiddenComp.HiddenItems.Remove(slot);
            Dirty(suit.Owner, hiddenComp);
            return;
        }

        if (Inventory.TryGetSlotEntity(wearer, slot, out var currentItem))
        {
            if (HasComp<ModularSuitPartComponent>(currentItem))
                return;
        }

        if (Container.Remove(itemUid, hiddenContainer))
            Inventory.TryEquip(wearer, itemUid, slot, force: true);
    }

    // Remove dependent-slot items first: clothing swaps otherwise drop them.
    private List<(string Slot, EntityUid Item)> TakeDependentSlotItems(EntityUid wearer, string slot)
    {
        var taken = new List<(string Slot, EntityUid Item)>();
        if (!TryComp<InventoryComponent>(wearer, out var inventory))
            return taken;

        foreach (var slotDef in inventory.Slots)
        {
            if (slotDef.DependsOn != slot)
                continue;

            if (Inventory.TryUnequip(wearer, slotDef.Name, out var item, silent: true, force: true, inventory: inventory))
                taken.Add((slotDef.Name, item.Value));
        }

        return taken;
    }

    private void ReturnDependentSlotItems(EntityUid wearer, List<(string Slot, EntityUid Item)> items)
    {
        foreach (var (slot, item) in items)
        {
            if (TerminatingOrDeleted(item))
                continue;

            if (Inventory.TryEquip(wearer, item, slot, silent: true))
                continue;

            _hands.PickupOrDrop(wearer, item, animateUser: false);
        }
    }

    private void UpdateActions(EntityUid suit)
    {
        if (!TryComp<ModularSuitComponent>(suit, out var suitComp) || suitComp.Wearer == null)
            return;

        if (TryComp<ClothingComponent>(suit, out var clothing) && clothing.InSlotFlag != null)
        {
            var ev = new GetItemActionsEvent(_actionContainer, suitComp.Wearer.Value, suit, clothing.InSlotFlag.Value);
            RaiseLocalEvent(suit, ev);
            if (ev.Actions.Count == 0)
                return;

            var granted = new HashSet<EntityUid>();
            foreach (var action in _actions.GetActions(suitComp.Wearer.Value))
                granted.Add(action.Owner);

            var missing = new List<EntityUid>();
            foreach (var action in ev.Actions)
            {
                if (!granted.Contains(action))
                    missing.Add(action);
            }

            if (missing.Count == 0)
                return;

            _actions.GrantActions(suitComp.Wearer.Value, missing, suit);
        }
    }

    private void OnPartEquippedAttempt(EntityUid uid, ModularSuitPartComponent component, BeingEquippedAttemptEvent args)
    {
        if (args.Cancelled)
            return;

        Popup.PopupEntity(Loc.GetString("modsuit-impossible-equipped-part"), args.EquipTarget, args.EquipTarget, PopupType.SmallCaution);
        args.Cancel();
    }

    private void OnPartUnequipped(Entity<ModularSuitPartComponent> ent, ref GotUnequippedEvent args)
    {
        Toggle.TryDeactivate(ent.Owner, ent.Owner, showPopup: false);
    }

    private void OnModuleInit(Entity<ModularSuitModuleComponent> ent, ref MapInitEvent args)
    {
        if (!string.IsNullOrEmpty(ent.Comp.ModuleId))
            return;

        ent.Comp.ModuleId = $"{ent.Comp.ModulePrefix}{Guid.NewGuid().ToString("N")[..6]}";
        Dirty(ent.Owner, ent.Comp);
    }

    public void SetModulePermanent(Entity<ModularSuitModuleComponent?> module, bool value)
    {
        if (!Resolve(module, ref module.Comp))
            return;

        module.Comp.IsPermanent = value;
        Dirty(module.Owner, module.Comp);
    }

    public virtual void SetActive(Entity<ModularSuitComponent> ent, bool active)
    {
        if (ent.Comp.Active == active)
            return;

        ent.Comp.Active = active;
        SetSealedToWearer(ent, active);
        SyncActivateAction(ent);
        Dirty(ent.Owner, ent.Comp);
    }

    protected virtual void OnUpstreamModuleWearerChanged(Entity<ModularSuitComponent> suit, EntityUid? oldWearer, EntityUid? newWearer)
    {
    }
}
