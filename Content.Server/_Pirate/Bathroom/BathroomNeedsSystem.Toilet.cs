// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.SecondSkin;
using Content.Server.Body.Systems;
using Content.Shared._Pirate.Bathroom;
using Content.Shared.Disposal.Unit.Events;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._Pirate.Bathroom;

public sealed partial class BathroomNeedsSystem
{
    private static readonly EntProtoId Dung = "PirateDung";

    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private InternalsSystem _internals = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;

    private readonly HashSet<Entity<BathroomNeedsComponent>> _smelling = new();

    private void InitializeToilet()
    {
        SubscribeLocalEvent<ToiletWasteComponent, GetVerbsEvent<InteractionVerb>>(OnGetToiletVerbs);
        SubscribeLocalEvent<ToiletWasteComponent, BeforeDisposalFlushEvent>(OnBeforeFlush);
    }

    private void OnGetToiletVerbs(Entity<ToiletWasteComponent> ent, ref GetVerbsEvent<InteractionVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !args.CanComplexInteract)
            return;

        var user = args.User;
        if (TryComp<BathroomNeedsComponent>(user, out var needs))
        {
            AddReliefVerb(args, (user, needs), ent, BathroomNeed.Bladder);
            AddReliefVerb(args, (user, needs), ent, BathroomNeed.Bowel);
        }

        if (ent.Comp.Unflushed)
        {
            args.Verbs.Add(new InteractionVerb
            {
                Text = Loc.GetString("bathroom-verb-flush"),
                Disabled = ent.Comp.Clogged,
                Message = ent.Comp.Clogged ? Loc.GetString("bathroom-verb-clogged") : null,
                Act = () =>
                {
                    if (ent.Comp.Clogged)
                        return;

                    Flush(ent);
                    Audio.PlayPvs(ent.Comp.FlushSound, ent);
                },
            });
        }

        if (ent.Comp.Dung > 0 && args.Hands != null)
        {
            args.Verbs.Add(new InteractionVerb
            {
                Text = Loc.GetString("bathroom-verb-take-dung"),
                Act = () =>
                {
                    if (ent.Comp.Dung <= 0)
                        return;

                    ent.Comp.Dung--;
                    _hands.PickupOrDrop(user, Spawn(Dung, Transform(user).Coordinates));
                },
            });
        }
    }

    private void OnBeforeFlush(Entity<ToiletWasteComponent> ent, ref BeforeDisposalFlushEvent args)
    {
        if (ent.Comp.Clogged)
            args.Cancel();
        else
            Flush(ent);
    }

    private void Flush(Entity<ToiletWasteComponent> ent)
    {
        ent.Comp.Unflushed = false;
        ent.Comp.Dung = 0;
        Dirty(ent);
    }

    private void AddWaste(Entity<ToiletWasteComponent> toilet, BathroomNeed need, EntityUid user)
    {
        if (!toilet.Comp.Unflushed)
        {
            toilet.Comp.Unflushed = true;
            toilet.Comp.NextSmell = _timing.CurTime + toilet.Comp.SmellDelay;
        }

        if (need == BathroomNeed.Bowel)
        {
            toilet.Comp.Dung = Math.Min(toilet.Comp.Dung + 1, toilet.Comp.MaxDung);
            if (_random.Prob(toilet.Comp.ClogChance))
            {
                toilet.Comp.Clogged = true;
                Popup.PopupEntity(Loc.GetString("bathroom-toilet-clogged"), toilet, user, PopupType.MediumCaution);
            }
        }

        Dirty(toilet);
    }

    private void UpdateSmell(TimeSpan now)
    {
        var query = EntityQueryEnumerator<ToiletWasteComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var toilet, out var xform))
        {
            if (!toilet.Unflushed || now < toilet.NextSmell)
                continue;

            toilet.NextSmell = now + toilet.SmellInterval;

            _smelling.Clear();
            _lookup.GetEntitiesInRange(xform.Coordinates, toilet.SmellRange, _smelling);
            foreach (var mob in _smelling)
            {
                // Air from a tank does not smell, and walls keep the smell in.
                if (!_mobState.IsAlive(mob)
                    || _internals.AreInternalsWorking(mob)
                    || !_interaction.InRangeUnobstructed(uid, mob.Owner, toilet.SmellRange))
                    continue;

                var ev = new ModifyDisgustEvent(toilet.SmellDisgust);
                RaiseLocalEvent(mob, ref ev);
            }
        }
    }
}
