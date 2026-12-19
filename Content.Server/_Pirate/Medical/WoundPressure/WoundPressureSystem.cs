// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.ActionBlocker;
using Content.Shared.Body.Components;
using Content.Shared.Body.Events;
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

        if (patient.Comp.BleedAmount <= 0 || _state.IsDead(patient) || !_hands.TryGetEmptyHand(user, out _))
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("pirate-wound-pressure-start"),
            Message = Loc.GetString("pirate-wound-pressure-description"),
            Act = () => TryApply(patient.Owner, user),
        });
    }

    public bool TryApply(EntityUid patient, EntityUid user)
    {
        // PullingSystem matches virtual hands by their blocker. Never use the dragged patient as blocker.
        if (HasComp<WoundPressureComponent>(patient) || !CanApply(patient, user) ||
            !_virtual.TrySpawnVirtualItemInHand(user, user, out var item))
            return false;

        AddComp<WoundPressureHandComponent>(item.Value).Patient = patient;
        var pressure = AddComp<WoundPressureComponent>(patient);
        pressure.User = user;
        pressure.HandItem = item.Value;
        return true;
    }

    private bool CanApply(EntityUid patient, EntityUid user)
        => !TerminatingOrDeleted(user) && TryComp<BloodstreamComponent>(patient, out var blood) &&
            blood.BleedAmount > 0 && !_state.IsDead(patient) && !_state.IsIncapacitated(user) &&
            _blocker.CanInteract(user, patient) && _interaction.InRangeAndAccessible(user, patient, range: 1.5f);

    private bool IsHolding(Entity<WoundPressureComponent> patient)
        => CanApply(patient, patient.Comp.User) && _hands.IsHolding(patient.Comp.User, patient.Comp.HandItem);

    private void OnBleed(Entity<WoundPressureComponent> patient, ref BleedModifierEvent args)
    {
        // Reduce only the blood lost this tick. Do not heal the underlying wound or increase clotting.
        if (IsHolding(patient))
            args.BleedAmount *= 0.5f;
    }

    private void OnReleased(Entity<HandsComponent> user, ref VirtualItemDeletedEvent args)
    {
        if (args.User == user.Owner && TryComp<WoundPressureHandComponent>(args.VirtualItem, out var hand) &&
            !TerminatingOrDeleted(hand.Patient) && TryComp<WoundPressureComponent>(hand.Patient, out var pressure) &&
            pressure.HandItem == args.VirtualItem)
            RemComp<WoundPressureComponent>(hand.Patient);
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
