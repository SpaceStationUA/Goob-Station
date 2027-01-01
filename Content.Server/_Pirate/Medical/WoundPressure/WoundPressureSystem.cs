// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Shitmed.Medical.Surgery.Traumas.Components;
using Content.Shared.ActionBlocker;
using Content.Shared.Body.Components;
using Content.Shared.Body.Events;
using Content.Shared.Body.Part;
using Content.Shared.Hands;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Mobs.Systems;
using Content.Shared.Verbs;

namespace Content.Server._Pirate.Medical.WoundPressure;

public sealed class WoundPressureSystem : EntitySystem
{
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedVirtualItemSystem _virtual = default!;
    [Dependency] private readonly MobStateSystem _state = default!;

    private float _delay;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<BloodstreamComponent, GetVerbsEvent<AlternativeVerb>>(OnVerbs);
        SubscribeLocalEvent<WoundPressureComponent, BleedModifierEvent>(OnBleed);
        SubscribeLocalEvent<HandsComponent, VirtualItemDeletedEvent>(OnReleased);
        SubscribeLocalEvent<WoundPressureComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnVerbs(Entity<BloodstreamComponent> patient, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract)
            return;

        if (TryComp<WoundPressureComponent>(patient, out var current))
        {
            if (user == current.User)
            {
                args.Verbs.Add(new AlternativeVerb
                {
                    Text = Loc.GetString("pirate-wound-pressure-release"),
                    Act = () => RemComp(patient.Owner, current),
                });
            }
            return;
        }

        if (!CanStart(patient.Owner, user))
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("pirate-wound-pressure-start"),
            Message = Loc.GetString("pirate-wound-pressure-description"),
            Act = () => TryApply(patient.Owner, user),
        });
    }

    public bool CanStart(EntityUid patient, EntityUid user, EntityUid? artery = null)
        => !HasComp<WoundPressureComponent>(artery ?? patient) && _hands.TryGetEmptyHand(user, out _) &&
            CanApply(patient, user, artery);

    public bool TryApply(EntityUid patient, EntityUid user, EntityUid? artery = null)
    {
        // PullingSystem matches virtual hands by their blocker. Never use the dragged patient as blocker.
        if (!CanStart(patient, user, artery) ||
            !_virtual.TrySpawnVirtualItemInHand(user, user, out var item))
            return false;

        var target = artery ?? patient;
        AddComp<WoundPressureHandComponent>(item.Value).Target = target;
        var pressure = AddComp<WoundPressureComponent>(target);
        pressure.Patient = patient;
        pressure.User = user;
        pressure.HandItem = item.Value;
        return true;
    }

    private bool CanApply(EntityUid patient, EntityUid user, EntityUid? artery)
    {
        if (TerminatingOrDeleted(user) || !TryComp<BloodstreamComponent>(patient, out var blood) ||
            _state.IsDead(patient) || _state.IsIncapacitated(user))
            return false;

        // A held artery can have no active bleeding. Release it if the injured limb detaches.
        if (artery is { } uid)
        {
            if (EntityManager.IsQueuedForDeletion(uid) || !HasComp<TraumaBloodlossComponent>(uid) ||
                !TryComp<TraumaComponent>(uid, out var trauma) ||
                !TryComp<BodyPartComponent>(trauma.HoldingWoundable, out var part) || part.Body != patient)
                return false;
        }
        else if (blood.BleedAmount <= 0)
            return false;

        return _blocker.CanInteract(user, patient) && _interaction.InRangeAndAccessible(user, patient, range: 1.5f);
    }

    private bool IsHolding(Entity<WoundPressureComponent> target)
        => CanApply(target.Comp.Patient, target.Comp.User, target.Owner == target.Comp.Patient ? null : target.Owner) &&
            _hands.IsHolding(target.Comp.User, target.Comp.HandItem);

    private void OnBleed(Entity<WoundPressureComponent> patient, ref BleedModifierEvent args)
    {
        // Reduce only the blood lost this tick. Do not heal the underlying wound or increase clotting.
        if (IsHolding(patient))
            args.BleedAmount *= 0.5f;
    }

    private void OnReleased(Entity<HandsComponent> user, ref VirtualItemDeletedEvent args)
    {
        if (args.User == user.Owner && TryComp<WoundPressureHandComponent>(args.VirtualItem, out var hand) &&
            !TerminatingOrDeleted(hand.Target) && TryComp<WoundPressureComponent>(hand.Target, out var pressure) &&
            pressure.HandItem == args.VirtualItem)
            RemComp<WoundPressureComponent>(hand.Target);
    }

    private void OnShutdown(Entity<WoundPressureComponent> patient, ref ComponentShutdown args)
    {
        if (!TerminatingOrDeleted(patient.Comp.HandItem))
            QueueDel(patient.Comp.HandItem);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        _delay -= frameTime;
        if (_delay > 0f)
            return;

        _delay = 0.5f;
        var patients = EntityQueryEnumerator<WoundPressureComponent>();
        while (patients.MoveNext(out var uid, out var pressure))
        {
            if (!IsHolding((uid, pressure)))
                RemCompDeferred<WoundPressureComponent>(uid);
        }
    }
}
