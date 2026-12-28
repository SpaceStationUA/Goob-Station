// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Movement.Systems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Plunger.Components;
using Content.Shared.Popups;
using Robust.Shared.Audio.Systems;

namespace Content.Shared._Pirate.Bathroom;

/// <summary>
/// The predicted part of <see cref="BathroomNeedsComponent"/>: movement speed and unclogging toilets.
/// </summary>
public abstract partial class SharedBathroomNeedsSystem : EntitySystem
{
    [Dependency] protected SharedAudioSystem Audio = default!;
    [Dependency] protected SharedDoAfterSystem DoAfter = default!;
    [Dependency] protected MovementSpeedModifierSystem Movement = default!;
    [Dependency] protected SharedPopupSystem Popup = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<BathroomNeedsComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshSpeed);
        SubscribeLocalEvent<ToiletWasteComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<ToiletWasteComponent, UnclogToiletDoAfterEvent>(OnUnclogged);
        SubscribeLocalEvent<ToiletWasteComponent, ExaminedEvent>(OnExamined);
    }

    public static bool IsStrong(BathroomNeedsComponent needs)
        => MathF.Max(needs.Bladder, needs.Bowel) >= needs.StrongThreshold;

    /// <summary>
    /// Mobs without thirst have no use for a bladder, and mobs without hunger have no use for a bowel.
    /// </summary>
    public bool HasNeed(EntityUid uid, BathroomNeed need)
        => need == BathroomNeed.Bladder ? HasComp<ThirstComponent>(uid) : HasComp<HungerComponent>(uid);

    /// <summary>
    /// Fills the bladder or the bowel, taking the species into account.
    /// </summary>
    public void AdjustNeed(Entity<BathroomNeedsComponent?> ent, BathroomNeed need, float amount)
    {
        if (!Resolve(ent, ref ent.Comp, false) || !HasNeed(ent, need))
            return;

        if (need == BathroomNeed.Bladder)
            SetNeed(ent, need, ent.Comp.Bladder + amount * ent.Comp.BladderMultiplier);
        else
            SetNeed(ent, need, ent.Comp.Bowel + amount * ent.Comp.BowelMultiplier);
    }

    public void SetNeed(Entity<BathroomNeedsComponent?> ent, BathroomNeed need, float value)
    {
        if (!Resolve(ent, ref ent.Comp, false))
            return;

        var wasStrong = IsStrong(ent.Comp);
        value = Math.Clamp(value, 0f, BathroomNeedsComponent.Max);
        float old;
        if (need == BathroomNeed.Bladder)
        {
            old = ent.Comp.Bladder;
            ent.Comp.Bladder = value;
        }
        else
        {
            old = ent.Comp.Bowel;
            ent.Comp.Bowel = value;
        }

        // The owner only sees whole percents, so do not send every tiny change.
        if ((int) old != (int) value)
            Dirty(ent);

        if (wasStrong != IsStrong(ent.Comp))
            Movement.RefreshMovementSpeedModifiers(ent);

        OnNeedChanged((ent, ent.Comp), need, old, value);
    }

    protected virtual void OnNeedChanged(Entity<BathroomNeedsComponent> ent, BathroomNeed need, float old, float value)
    {
    }

    private void OnRefreshSpeed(Entity<BathroomNeedsComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        if (IsStrong(ent.Comp))
            args.ModifySpeed(ent.Comp.StrongSpeedModifier, ent.Comp.StrongSpeedModifier);

        if (ent.Comp.Relieved)
            args.ModifySpeed(ent.Comp.ReliefSpeedModifier, ent.Comp.ReliefSpeedModifier);
    }

    private void OnInteractUsing(Entity<ToiletWasteComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !ent.Comp.Clogged || !TryComp<PlungerComponent>(args.Used, out var plunger))
            return;

        // Handled, so that the regular plunger loot has to wait until the toilet works again.
        args.Handled = true;
        DoAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, args.User, plunger.PlungeDuration,
            new UnclogToiletDoAfterEvent(), ent, target: ent, used: args.Used)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        });
    }

    private void OnUnclogged(Entity<ToiletWasteComponent> ent, ref UnclogToiletDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || !ent.Comp.Clogged)
            return;

        args.Handled = true;
        ent.Comp.Clogged = false;
        Dirty(ent);
        Audio.PlayPredicted(ent.Comp.UnclogSound, ent, args.User);
        Popup.PopupClient(Loc.GetString("bathroom-toilet-unclogged"), ent, args.User);
    }

    private void OnExamined(Entity<ToiletWasteComponent> ent, ref ExaminedEvent args)
    {
        if (ent.Comp.Clogged)
            args.PushMarkup(Loc.GetString("bathroom-toilet-examine-clogged"));

        if (ent.Comp.Unflushed)
            args.PushMarkup(Loc.GetString("bathroom-toilet-examine-unflushed"));
    }
}
