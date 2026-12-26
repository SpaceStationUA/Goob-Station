// SPDX-FileCopyrightText: 2026 Starlight contributors
// SPDX-License-Identifier: MIT

using Content.Shared._Pirate.Silicons;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Lock;
using Content.Shared.Popups;
using Content.Shared.Radio.Components;
using Content.Shared.Silicons.Borgs;
using Content.Shared.Silicons.Borgs.Components;
using Content.Shared.Wires;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server.Silicons.Borgs;

public sealed partial class BorgSwitchableTypeSystem
{
    [Dependency] private readonly ISharedAdminLogManager _adminLog = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly LockSystem _lock = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedWiresSystem _wires = default!;

    public override void Initialize()
    {
        base.Initialize();
        Subs.BuiEvents<BorgSwitchableTypeComponent>(BorgUiKey.Key, sub =>
            sub.Event<BorgResetChassisBuiMessage>(OnResetChassis));
        SubscribeLocalEvent<BorgSwitchableTypeComponent, DoAfterAttemptEvent<BorgResetChassisDoAfterEvent>>(OnResetAttempt);
        SubscribeLocalEvent<BorgSwitchableTypeComponent, BorgResetChassisDoAfterEvent>(OnResetComplete);
    }

    private bool CanService(EntityUid borg, EntityUid user)
    {
        return borg != user && CanResetChassis(borg) &&
               _userInterface.IsUiOpen(borg, BorgUiKey.Key, user) &&
               !_lock.IsLocked(borg) && _wires.IsPanelOpen(borg) &&
               _interaction.InRangeAndAccessible(user, borg);
    }

    private bool OptionalModulesRemoved(EntityUid borg, EntityUid user)
    {
        if (!TryComp<BorgChassisComponent>(borg, out var chassis))
            return false;

        foreach (var id in chassis.ModuleContainer.ContainedEntities)
        {
            if (TryComp<BorgModuleComponent>(id, out var module) && !_borgSystem.CanRemoveModule((id, module)))
                continue;

            _popup.PopupEntity(Loc.GetString("borg-reset-modules-installed"), borg, user);
            return false;
        }

        return true;
    }

    private void OnResetChassis(Entity<BorgSwitchableTypeComponent> borg, ref BorgResetChassisBuiMessage args)
    {
        if (!CanService(borg, args.Actor) || !OptionalModulesRemoved(borg, args.Actor))
            return;

        var doAfter = new DoAfterArgs(EntityManager, args.Actor, TimeSpan.FromSeconds(10),
            new BorgResetChassisDoAfterEvent(), borg, target: borg)
        {
            BreakOnDamage = true,
            BreakOnMove = true,
            AttemptFrequency = AttemptFrequency.EveryTick,
        };

        if (_doAfter.TryStartDoAfter(doAfter))
            _popup.PopupEntity(Loc.GetString("borg-reset-chassis-start-popup"), borg, borg, PopupType.LargeCaution);
    }

    private void OnResetAttempt(Entity<BorgSwitchableTypeComponent> borg,
        ref DoAfterAttemptEvent<BorgResetChassisDoAfterEvent> args)
    {
        if (!CanService(borg, args.Event.User))
            args.Cancel();
    }

    private void OnResetComplete(Entity<BorgSwitchableTypeComponent> borg, ref BorgResetChassisDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || !CanService(borg, args.User) ||
            !OptionalModulesRemoved(borg, args.User) ||
            !Prototypes.Resolve(borg.Comp.SelectedBorgType, out var previous))
            return;

        args.Handled = true;
        var chassis = (borg.Owner, Comp<BorgChassisComponent>(borg));
        _borgSystem.RemoveChassisModules(chassis);
        _borgSystem.SetMaxModules(chassis, 0);
        _borgSystem.SetModuleWhitelist(chassis, null);

        // Pirate: inventory and ObeyAI already belong to the chassis. Keep their live state.
        if (previous.AddComponents is { } added && MetaData(borg).EntityPrototype is { } proto)
        {
            var remove = new ComponentRegistry();
            foreach (var (name, entry) in added)
            {
                if (!proto.Components.ContainsKey(name))
                    remove.Add(name, entry);
            }
            EntityManager.RemoveComponents(borg, remove);
        }

        if (TryComp<InventoryComponent>(borg, out var inventory))
        {
            _inventorySystem.SetTemplateId((borg.Owner, inventory), "borg");
            if (previous.AddComponents?.ContainsKey("Inventory") == true)
                _inventorySystem.SetDisplacements((borg.Owner, inventory), new(), new(), new());
        }

        if (TryComp<IntrinsicRadioTransmitterComponent>(borg, out var transmitter))
            transmitter.Channels = [.. borg.Comp.InherentRadioChannels];
        if (TryComp<ActiveRadioComponent>(borg, out var radio))
            radio.Channels = [.. borg.Comp.InherentRadioChannels];
        if (TryComp<BorgTransponderComponent>(borg, out var transponder))
        {
            var sprite = Prototypes.Index<BorgSubtypePrototype>("generic_default").SpritePath;
            _borgSystem.SetTransponderSprite((borg.Owner, transponder), new SpriteSpecifier.Rsi(sprite, "robot"));
            _borgSystem.SetTransponderName((borg.Owner, transponder), Loc.GetString("borg-reset-transponder"));
        }

        borg.Comp.SelectedBorgType = null;
        if (TryComp<BorgSwitchableSubtypeComponent>(borg, out var subtype))
        {
            subtype.BorgSubtype = null;
            Dirty(borg.Owner, subtype);
        }

        EnsureComp<BorgChassisResetComponent>(borg);
        _actionsSystem.AddAction(borg, ref borg.Comp.SelectTypeAction, ActionId);
        Dirty(borg);
        UpdateEntityAppearance(borg);
        _popup.PopupEntity(Loc.GetString("borg-reset-chassis-popup", ("name", Name(borg))), borg);
        _adminLog.Add(LogType.Action, LogImpact.High,
            $"{ToPrettyString(args.User):player} reset {ToPrettyString(borg.Owner)} from {previous.ID}.");
    }
}
