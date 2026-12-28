// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server.Fluids.EntitySystems;
using Content.Shared._Pirate.Bathroom;
using Content.Shared.Buckle.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.IdentityManagement;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.Player;

namespace Content.Server._Pirate.Bathroom;

public sealed partial class BathroomNeedsSystem
{
    [Dependency] private OpenableSystem _openable = default!;
    [Dependency] private PuddleSystem _puddle = default!;

    private void InitializeRelief()
    {
        SubscribeLocalEvent<BathroomNeedsComponent, DoAfterAttemptEvent<RelieveDoAfterEvent>>(OnRelieveAttempt);
        SubscribeLocalEvent<BathroomNeedsComponent, RelieveDoAfterEvent>(OnRelieved);
        SubscribeLocalEvent<BathroomNeedsComponent, GetVerbsEvent<InteractionVerb>>(OnGetSampleVerb);
        SubscribeLocalEvent<BathroomNeedsComponent, UrineSampleDoAfterEvent>(OnSampled);
    }

    /// <summary>
    /// Checks everything about the toilet itself.
    /// </summary>
    private bool CanUseToilet(EntityUid user, Entity<ToiletWasteComponent> toilet, BathroomNeed need, out string? reason)
    {
        reason = null;
        if (toilet.Comp.Clogged)
            reason = "bathroom-verb-clogged";
        else if (TryComp<StrapComponent>(toilet, out var strap) && strap.BuckledEntities.Any(e => e != user))
            reason = "bathroom-verb-occupied";
        else if (need == BathroomNeed.Bowel && CompOrNull<BuckleComponent>(user)?.BuckledTo != toilet.Owner)
            reason = "bathroom-verb-need-sitting";

        return reason == null;
    }

    private void AddReliefVerb(GetVerbsEvent<InteractionVerb> args, Entity<BathroomNeedsComponent> user, Entity<ToiletWasteComponent> toilet, BathroomNeed need)
    {
        var value = need == BathroomNeed.Bladder ? user.Comp.Bladder : user.Comp.Bowel;
        string? reason = "bathroom-verb-not-needed";
        var allowed = value >= user.Comp.MinToRelieve && CanUseToilet(user, toilet, need, out reason);

        args.Verbs.Add(new InteractionVerb
        {
            Text = Loc.GetString($"bathroom-verb-{Key(need)}"),
            Disabled = !allowed,
            Message = reason == null ? null : Loc.GetString(reason),
            Act = () => StartRelief(user, toilet, need),
        });
    }

    private void StartRelief(Entity<BathroomNeedsComponent> user, Entity<ToiletWasteComponent> toilet, BathroomNeed need)
    {
        if (!CanUseToilet(user, toilet, need, out _))
            return;

        var time = need == BathroomNeed.Bladder ? user.Comp.BladderTime : user.Comp.BowelTime;
        if (DoAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, time, new RelieveDoAfterEvent(need), user, target: toilet)
            {
                BreakOnMove = true,
                BreakOnDamage = true,
                AttemptFrequency = AttemptFrequency.EveryTick,
                DuplicateCondition = DuplicateConditions.SameEvent,
                MultiplyDelay = false, // Fast hands do not help here.
            }, out var id))
            user.Comp.DoAfter = id;
    }

    private void OnRelieveAttempt(Entity<BathroomNeedsComponent> ent, ref DoAfterAttemptEvent<RelieveDoAfterEvent> args)
    {
        if (args.DoAfter.Args.Target is not { } target
            || !TryComp<ToiletWasteComponent>(target, out var toilet)
            || !CanUseToilet(ent, (target, toilet), args.Event.Need, out _))
            args.Cancel();
    }

    private void OnRelieved(Entity<BathroomNeedsComponent> ent, ref RelieveDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || !TryComp<ToiletWasteComponent>(args.Target, out var toilet))
            return;

        args.Handled = true;
        var value = args.Need == BathroomNeed.Bladder ? ent.Comp.Bladder : ent.Comp.Bowel;
        UseToilet(ent, (args.Target.Value, toilet), args.Need);
        if (value < ent.Comp.UrgeThreshold)
            return;

        SetRelieved(ent, true);
        Popup.PopupEntity(Loc.GetString("bathroom-relieved"), ent, ent);
    }

    private void UseToilet(Entity<BathroomNeedsComponent> user, Entity<ToiletWasteComponent> toilet, BathroomNeed need)
    {
        Empty(user, need);
        Audio.PlayPvs(need == BathroomNeed.Bladder ? user.Comp.BladderSound : user.Comp.BowelSound, toilet);
        AddWaste(toilet, need, user);
    }

    private void Empty(Entity<BathroomNeedsComponent> ent, BathroomNeed need)
    {
        SetNeed(ent.AsNullable(), need, 0);
        if (need == BathroomNeed.Bladder)
            ent.Comp.Traces.Clear();
    }

    private void HaveAccident(Entity<BathroomNeedsComponent> ent, BathroomNeed need, string? message = null)
    {
        if (CompOrNull<BuckleComponent>(ent)?.BuckledTo is { } strap
            && TryComp<ToiletWasteComponent>(strap, out var toilet)
            && !toilet.Clogged)
        {
            UseToilet(ent, (strap, toilet), need);
            return;
        }

        if (need == BathroomNeed.Bladder)
        {
            _puddle.TrySpillAt(ent, GetUrine(ent, ent.Comp.Bladder * ent.Comp.UrinePerPoint), out _);
        }
        else
        {
            Spawn(ent.Comp.DungPrototype, Transform(ent).Coordinates);
            Audio.PlayPvs(ent.Comp.BowelSound, ent);
        }

        Empty(ent, need);

        var key = Key(need);
        Popup.PopupEntity(Loc.GetString(message ?? $"bathroom-accident-{key}"), ent, ent, PopupType.LargeCaution);
        Popup.PopupEntity(Loc.GetString($"bathroom-accident-{key}-others", ("user", Identity.Entity(ent, EntityManager))),
            ent, Filter.PvsExcept(ent), true, PopupType.MediumCaution);
    }

    private Solution GetUrine(Entity<BathroomNeedsComponent> ent, FixedPoint2 amount)
    {
        var urine = new Solution(ent.Comp.UrineReagent, amount);
        foreach (var trace in ent.Comp.Traces)
        {
            urine.AddReagent(trace, ent.Comp.TraceAmount);
        }

        return urine;
    }

    private void OnGetSampleVerb(Entity<BathroomNeedsComponent> ent, ref GetVerbsEvent<InteractionVerb> args)
    {
        if (args.User != ent.Owner
            || !args.CanInteract
            || !args.CanComplexInteract
            || args.Using is not { } container
            || !_solutions.TryGetRefillableSolution(container, out _, out _))
            return;

        var enough = ent.Comp.Bladder >= ent.Comp.MinToRelieve;
        args.Verbs.Add(new InteractionVerb
        {
            Text = Loc.GetString("bathroom-verb-sample"),
            Disabled = !enough,
            Message = enough ? null : Loc.GetString("bathroom-verb-not-needed"),
            Act = () => DoAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, ent, ent.Comp.BladderTime, new UrineSampleDoAfterEvent(), ent, used: container)
            {
                BreakOnMove = true,
                BreakOnDamage = true,
                NeedHand = true,
                DuplicateCondition = DuplicateConditions.SameEvent,
                MultiplyDelay = false, // Fast hands do not help here.
            }),
        });
    }

    private void OnSampled(Entity<BathroomNeedsComponent> ent, ref UrineSampleDoAfterEvent args)
    {
        if (args.Cancelled
            || args.Handled
            || args.Used is not { } container
            || _openable.IsClosed(container, ent)
            || !_solutions.TryGetRefillableSolution(container, out var target, out var contents))
            return;

        args.Handled = true;

        // The traces have to fit in as well.
        var room = contents.AvailableVolume - ent.Comp.TraceAmount * ent.Comp.Traces.Count;
        var amount = FixedPoint2.Min(room, ent.Comp.Bladder * ent.Comp.UrinePerPoint);
        if (amount <= FixedPoint2.Zero || !_solutions.TryAddSolution(target.Value, GetUrine(ent, amount)))
            return;

        Audio.PlayPvs(ent.Comp.BladderSound, ent);
        var left = ent.Comp.Bladder - amount.Float() / ent.Comp.UrinePerPoint;
        if (left < 1)
            Empty(ent, BathroomNeed.Bladder);
        else
            SetNeed(ent.AsNullable(), BathroomNeed.Bladder, left);
    }
}
