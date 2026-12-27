// SPDX-FileCopyrightText: 2023-2026 RMC-14
// SPDX-License-Identifier: MIT

using Content.Shared._Afterlight.Silicons.Synths.Body;
using Content.Shared._Pirate.Input;
using Content.Shared._Pirate.Pushup;
using Content.Shared.ActionBlocker;
using Content.Shared.Body.Components;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Buckle.Components;
using Content.Shared.Chat;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.Inventory;
using Content.Shared.Item;
using Content.Shared.Mobs.Systems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Popups;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Robust.Shared.Containers;
using Robust.Shared.Input.Binding;
using Robust.Shared.Player;

namespace Content.Server._Pirate.Pushup;

// Pirate: RMC-14 #10794, using voluntary crawling, local stamina and a server-authoritative do-after.
public sealed class RMCPushupSystem : EntitySystem
{
    [Dependency] private readonly ActionBlockerSystem _actionBlocker = default!;
    [Dependency] private readonly SharedBodySystem _body = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly HungerSystem _hunger = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedItemSystem _item = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly MobThresholdSystem _mobThreshold = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedStaminaSystem _stamina = default!;
    [Dependency] private readonly StandingStateSystem _standing = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<RMCPushupComponent, EmoteEvent>(OnEmote);
        SubscribeLocalEvent<RMCPushupComponent, DoAfterAttemptEvent<RMCPushupDoAfterEvent>>(OnAttempt);
        SubscribeLocalEvent<RMCPushupComponent, RMCPushupDoAfterEvent>(OnDoAfter);
        SubscribeNetworkEvent<RMCPushupSelectedEvent>(OnSelected);

        CommandBinds.Builder
            .Bind(CrewKeyFunctions.RMCPushup, InputCmdHandler.FromDelegate(
                s => Start(s?.AttachedEntity, RMCPushupForm.Proper, false), handle: false))
            .Bind(CrewKeyFunctions.RMCWeakPushup, InputCmdHandler.FromDelegate(
                s => Start(s?.AttachedEntity, RMCPushupForm.Knees, false), handle: false))
            .Bind(CrewKeyFunctions.RMCPushupRoutine, InputCmdHandler.FromDelegate(
                s => Start(s?.AttachedEntity, null, true), handle: false))
            .Register<RMCPushupSystem>();
    }

    public override void Shutdown()
    {
        CommandBinds.Unregister<RMCPushupSystem>();
        base.Shutdown();
    }

    private void OnEmote(Entity<RMCPushupComponent> ent, ref EmoteEvent args)
    {
        if (args.Emote.ID != "RMCPushupRoutine")
            return;

        args.Handled = true;
        Start(ent.Owner, null, true);
    }

    private void OnSelected(RMCPushupSelectedEvent args, EntitySessionEventArgs session)
    {
        if (args.Form is RMCPushupForm.Proper or RMCPushupForm.Knees)
            Start(session.SenderSession.AttachedEntity, args.Form, true);
    }

    private void Start(EntityUid? user, RMCPushupForm? form, bool routine)
    {
        if (user is not { } uid || !TryComp<RMCPushupComponent>(uid, out var pushup))
            return;

        Entity<RMCPushupComponent> ent = (uid, pushup);
        if (pushup.CurrentDoAfter is { } active)
        {
            _doAfter.Cancel(uid, active);
            return;
        }

        if (BlockedReason(ent) is { } reason)
        {
            _popup.PopupEntity(Loc.GetString(reason), uid, uid, PopupType.SmallCaution);
            return;
        }

        if (form == null)
        {
            if (TryComp<ActorComponent>(uid, out var actor))
                RaiseNetworkEvent(new RMCPushupMenuEvent(), actor.PlayerSession);
            return;
        }

        var args = new DoAfterArgs(EntityManager, uid, pushup.Duration, new RMCPushupDoAfterEvent(), uid)
        {
            AttemptFrequency = AttemptFrequency.EveryTick,
            BreakOnDamage = true,
            BreakOnMove = true,
            MultiplyDelay = false,
            DuplicateCondition = DuplicateConditions.SameEvent,
        };

        pushup.Form = form.Value;
        pushup.Routine = routine;
        pushup.Count = 0;
        if (!_doAfter.TryStartDoAfter(args, out var id) || !_doAfter.IsRunning(id))
            return;

        pushup.CurrentDoAfter = id.Value.Index;
        pushup.Active = true;
        Dirty(ent);
        if (routine)
            Announce(ent, "start");
    }

    private void OnAttempt(Entity<RMCPushupComponent> ent, ref DoAfterAttemptEvent<RMCPushupDoAfterEvent> args)
    {
        if (BlockedReason(ent, checkLimbs: false) != null)
            args.Cancel();
    }

    private void OnDoAfter(Entity<RMCPushupComponent> ent, ref RMCPushupDoAfterEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        if (args.Cancelled || BlockedReason(ent) != null || !TryComp<StaminaComponent>(ent, out var stamina))
        {
            if (ent.Comp.Routine)
                _popup.PopupEntity(Loc.GetString("rmc-pushup-stop", ("user", ent.Owner)), ent);
            Stop(ent);
            return;
        }

        ent.Comp.Count++;
        var limit = stamina.CritThreshold * (1f - ent.Comp.MinimumStaminaFraction);
        var cost = Math.Min(StaminaCost(ent), limit - stamina.StaminaDamage);
        if (cost > 0 && _stamina.UniversalStaminaDamageModifier > 0)
        {
            // Never knock someone out for exercising, even with a custom stamina damage multiplier.
            _stamina.TakeStaminaDamage(ent, cost / _stamina.UniversalStaminaDamageModifier, stamina,
                source: ent.Owner, visual: false, ignoreResist: true);
        }

        Announce(ent, ent.Comp.Routine ? "routine" : "single", PopupType.Medium);
        if (ent.Comp.Routine && stamina.StaminaDamage >= limit - 0.001f)
            _popup.PopupEntity(Loc.GetString("rmc-pushup-too-tired"), ent, ent.Owner, PopupType.MediumCaution);
        else if (ent.Comp.Active && ent.Comp.Routine)
        {
            args.Repeat = true;
            return;
        }

        Stop(ent);
    }

    private void Announce(Entity<RMCPushupComponent> ent, string action, PopupType type = PopupType.Small)
    {
        var form = ent.Comp.Form == RMCPushupForm.Knees ? "knees" : "proper";
        _popup.PopupEntity(Loc.GetString($"rmc-pushup-{action}-{form}",
            ("user", ent.Owner), ("count", ent.Comp.Count)), ent, type);
    }

    private void Stop(Entity<RMCPushupComponent> ent)
    {
        ent.Comp.Active = false;
        ent.Comp.Routine = false;
        ent.Comp.CurrentDoAfter = null;
        Dirty(ent);
    }

    private string? BlockedReason(Entity<RMCPushupComponent> ent, bool checkLimbs = true)
    {
        if (!_actionBlocker.CanInteract(ent, null) || _mobState.IsIncapacitated(ent))
            return "rmc-pushup-cant-interact";
        if (TryComp<BuckleComponent>(ent, out var buckle) && buckle.Buckled)
            return "rmc-pushup-buckled";
        if (_container.IsEntityInContainer(ent))
            return "rmc-pushup-invalid-location";
        if (!TryComp<KnockedDownComponent>(ent, out var down) || down.AutoStand || !_standing.IsDown(ent.Owner))
            return "rmc-pushup-must-rest";
        if (!TryComp<StaminaComponent>(ent, out var stamina) || stamina.Critical ||
            stamina.StaminaDamage >= stamina.CritThreshold * (1f - ent.Comp.MinimumStaminaFraction) - 0.001f)
            return "rmc-pushup-too-weak";
        if (checkLimbs && !HasRequiredLimbs(ent))
            return "rmc-pushup-missing-limbs";

        return null;
    }

    private bool HasRequiredLimbs(EntityUid user)
    {
        if (!TryComp<BodyComponent>(user, out var body))
            return false;

        // Pirate body parts are flags. Check both sides in one traversal per rep.
        const BodyPartType required = BodyPartType.Arm | BodyPartType.Hand | BodyPartType.Leg | BodyPartType.Foot;
        var left = BodyPartType.Other;
        var right = BodyPartType.Other;
        foreach (var (_, part) in _body.GetBodyChildren(user, body))
        {
            if (part.Symmetry == BodyPartSymmetry.Left)
                left |= part.PartType;
            else if (part.Symmetry == BodyPartSymmetry.Right)
                right |= part.PartType;
        }

        return (left & right & required) == required;
    }

    private float StaminaCost(Entity<RMCPushupComponent> ent)
    {
        if (HasComp<SynthBloodstreamComponent>(ent))
            return 0;

        // Pirate has no RMC marine endurance skill. Use the base cost plus equipment and condition.
        var cost = ent.Comp.BaseStaminaCost;
        var slots = _inventory.GetSlotEnumerator(ent.Owner, SlotFlags.OUTERCLOTHING | SlotFlags.BACK);
        while (slots.NextItem(out var itemUid))
        {
            if (!TryComp<ItemComponent>(itemUid, out var item))
                continue;

            var weight = Math.Max(1, _item.GetItemSizeWeight(item.Size));
            var itemClass = Math.Clamp(1 + (int) Math.Floor(Math.Log2(weight)), 1, 5);
            cost += itemClass * ent.Comp.GearClassModifier;
        }

        if (TryComp<HungerComponent>(ent, out var hunger) && _hunger.GetHungerThreshold(hunger) <= HungerThreshold.Starving)
            cost += ent.Comp.StarvingModifier;

        if (TryComp<DamageableComponent>(ent, out var damageable) &&
            _mobThreshold.TryGetIncapPercentage(ent, damageable.TotalDamage, out var fraction) &&
            fraction >= FixedPoint2.New(ent.Comp.InjuredThreshold))
            cost += ent.Comp.InjuredModifier;

        if (ent.Comp.Form == RMCPushupForm.Knees)
            cost += ent.Comp.KneeModifier;

        return Math.Max(ent.Comp.MinimumStaminaCost, cost);
    }
}
