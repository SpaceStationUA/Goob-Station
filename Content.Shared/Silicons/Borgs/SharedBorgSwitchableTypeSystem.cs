// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._CorvaxNext.Silicons.Borgs.Components;
using Content.Shared._DV.Silicons.Laws;
using Content.Shared._Pirate.MalfAI;
using Content.Shared.Actions;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Silicons.Borgs.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Shared.Silicons.Borgs;

/// <summary>
/// Implements borg type switching.
/// </summary>
/// <seealso cref="BorgSwitchableTypeComponent"/>
public abstract class SharedBorgSwitchableTypeSystem : EntitySystem
{
    [Dependency] protected readonly SharedActionsSystem _actionsSystem = default!; // Pirate: chassis reset
    [Dependency] protected readonly SharedUserInterfaceSystem _userInterface = default!; // Pirate: chassis reset
    [Dependency] protected readonly IPrototypeManager Prototypes = default!;
    [Dependency] private readonly InteractionPopupSystem _interactionPopup = default!;

    public static readonly EntProtoId ActionId = "ActionSelectBorgType";

    // Pirate: visual defaults for a blank chassis.
    private static readonly ProtoId<BorgTypePrototype> DefaultType = "generic";
    protected static readonly ProtoId<BorgSubtypePrototype> DefaultSubtype = "generic_default";

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<BorgSwitchableTypeComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<BorgSwitchableTypeComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<BorgSwitchableTypeComponent, BorgToggleSelectTypeEvent>(OnSelectBorgTypeAction);

        Subs.BuiEvents<BorgSwitchableTypeComponent>(BorgSwitchableTypeUiKey.SelectBorgType,
            sub =>
            {
                sub.Event<BorgSelectTypeMessage>(SelectTypeMessageHandler);
            });
    }

    //
    // UI-adjacent code
    //

    private void OnMapInit(Entity<BorgSwitchableTypeComponent> ent, ref MapInitEvent args)
    {
        _actionsSystem.AddAction(ent, ref ent.Comp.SelectTypeAction, ActionId);
        Dirty(ent);
        // Goob start
        if (ent.Comp.SelectedBorgType != null &&
            TryComp(ent, out BorgSwitchableSubtypeComponent? subtype) &&
            subtype.BorgSubtype != null)
        {
            SelectBorgModule(ent, ent.Comp.SelectedBorgType.Value, subtype.BorgSubtype.Value);
        }
        // Goob end
    }

    private void OnShutdown(Entity<BorgSwitchableTypeComponent> ent, ref ComponentShutdown args)
    {
        _actionsSystem.RemoveAction(ent.Owner, ent.Comp.SelectTypeAction);
    }

    private void OnSelectBorgTypeAction(Entity<BorgSwitchableTypeComponent> ent, ref BorgToggleSelectTypeEvent args)
    {
        if (args.Handled || !TryComp<ActorComponent>(ent, out var actor))
            return;

        args.Handled = true;

        _userInterface.TryToggleUi((ent.Owner, null), BorgSwitchableTypeUiKey.SelectBorgType, actor.PlayerSession);
    }

    private void SelectTypeMessageHandler(Entity<BorgSwitchableTypeComponent> ent, ref BorgSelectTypeMessage args)
    {
        if (args.Actor != ent.Owner || ent.Comp.SelectedBorgType != null) // Pirate: only the borg can pick a type.
            return;

        #region Pirate: update borg sprite layers with their RSI states (check that the skin matches the selected chassis)
        if (!Prototypes.HasIndex(args.Prototype) ||
            !Prototypes.TryIndex(args.Subtype, out var subtype) ||
            subtype.ParentBorgType != args.Prototype)
            return; // GOOB
        #endregion

        SelectBorgModule(ent, args.Prototype, args.Subtype); // GOOB
    }

    // Pirate: only standard station cyborgs with their own brain can be serviced.
    public bool CanResetChassis(EntityUid uid)
    {
        return TryComp<BorgSwitchableTypeComponent>(uid, out var type)
               && type.SelectedBorgType != null
               && HasComp<SlavedBorgComponent>(uid)
               && !HasComp<AiRemoteControllerComponent>(uid)
               && !HasComp<MalfAiControlledComponent>(uid);
    }

    //
    // Implementation
    //

    protected virtual void SelectBorgModule(
        Entity<BorgSwitchableTypeComponent> ent,
        ProtoId<BorgTypePrototype> borgType,
        ProtoId<BorgSubtypePrototype> borgSubtype) // GOOB
    {
        ent.Comp.SelectedBorgType = borgType;
        if (TryComp(ent, out BorgSwitchableSubtypeComponent? subtype))
            subtype.BorgSubtype = borgSubtype; // GOOB

        _actionsSystem.RemoveAction(ent.Owner, ent.Comp.SelectTypeAction);
        _userInterface.CloseUi(ent.Owner, BorgSwitchableTypeUiKey.SelectBorgType); // GOOB
        ent.Comp.SelectTypeAction = null;
        Dirty(ent);
        if (subtype != null)
            Dirty(ent.Owner, subtype);

        UpdateEntityAppearance(ent);
    }

    protected void UpdateEntityAppearance(Entity<BorgSwitchableTypeComponent> entity)
    {
        // Pirate: a blank chassis uses the original robot layers, including after a reset.
        if (entity.Comp.SelectedBorgType == null)
        {
            UpdateEntityAppearance(entity, Prototypes.Index(DefaultType), Prototypes.Index(DefaultSubtype));
            return;
        }

        if (!Prototypes.Resolve(entity.Comp.SelectedBorgType, out var proto) || // GOOB
            !TryComp(entity, out BorgSwitchableSubtypeComponent? subtype) ||
            !Prototypes.Resolve(subtype.BorgSubtype, out var subtypeProto))
        {
            // <Goob>
            if (proto is not null)
                UpdateEntityAppearance(entity, proto);
            // </Goob>
            return;
        }

        UpdateEntityAppearance(entity, proto, subtypeProto);
    }

    protected virtual void UpdateEntityAppearance(
        Entity<BorgSwitchableTypeComponent> entity,
        BorgTypePrototype prototype,
        BorgSubtypePrototype? subtypePrototype = null) // GOOB
    {
        if (TryComp(entity, out InteractionPopupComponent? popup))
        {
            _interactionPopup.SetInteractSuccessString((entity.Owner, popup), prototype.PetSuccessString);
            _interactionPopup.SetInteractFailureString((entity.Owner, popup), prototype.PetFailureString);
        }

        if (TryComp(entity, out FootstepModifierComponent? footstepModifier))
        {
            footstepModifier.FootstepSoundCollection = prototype.FootstepCollection;
        }

        // Pirate: animated subtypes can have different idle and moving states.
        if ((subtypePrototype?.SpriteBodyMovementState ?? prototype.SpriteBodyMovementState) is { } movementState)
        {
            var spriteMovement = EnsureComp<SpriteMovementComponent>(entity);
            spriteMovement.NoMovementLayers.Clear();
            spriteMovement.NoMovementLayers["movement"] = new PrototypeLayerData
            {
                State = subtypePrototype?.SpriteBodyState ?? prototype.SpriteBodyState,
            };
            spriteMovement.MovementLayers.Clear();
            spriteMovement.MovementLayers["movement"] = new PrototypeLayerData
            {
                State = movementState,
            };
        }
        else
        {
            RemComp<SpriteMovementComponent>(entity);
        }
    }
}
