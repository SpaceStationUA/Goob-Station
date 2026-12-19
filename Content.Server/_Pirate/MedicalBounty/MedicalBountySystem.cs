// SPDX-License-Identifier: AGPL-3.0-or-later
// Adapted from Frontier Station's MedicalBountySystem.

using System.Linq;
using Content.Server._Pirate.Contracts;
using Content.Server.Administration.Logs;
using Content.Server.Body.Systems;
using Content.Server.Hands.Systems;
using Content.Server.Popups;
using Content.Server.Power.EntitySystems;
using Content.Server.Stack;
using Content.Server.Station.Systems;
using Content.Shared._Pirate.MedicalBounty;
using Content.Shared._Shitmed.Damage;
using Content.Shared._Shitmed.Medical.Surgery.Traumas;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Systems;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Body.Part;
using Content.Shared.Cargo;
using Content.Shared.Cargo.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Database;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Power;
using Content.Shared.UserInterface;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._Pirate.MedicalBounty;

public sealed class MedicalBountySystem : EntitySystem
{
    [Dependency] private readonly IAdminLogManager _adminLog = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly BloodstreamSystem _bloodstream = default!;
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;
    [Dependency] private readonly ContractTargetSystem _contractTargets = default!;
    [Dependency] private readonly HandsSystem _hands = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly PowerReceiverSystem _power = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly StackSystem _stack = default!;
    [Dependency] private readonly StationSystem _station = default!;
    [Dependency] private readonly SharedCargoSystem _cargo = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;

    private const MedicalBountyRedemptionUiKey Key = MedicalBountyRedemptionUiKey.Key;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MedicalBountyComponent, MapInitEvent>(InitializePatient, after: new[] { typeof(BodySystem) });
        SubscribeLocalEvent<BodyPartComponent, BeforeTraumaInducedEvent>(OnBeforeTraumaInduced);
        SubscribeLocalEvent<MedicalBountyComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<MedicalBountyComponent, DamageChangedEvent>(OnPatientChanged);
        SubscribeLocalEvent<MedicalBountyComponent, MobStateChangedEvent>(OnPatientChanged);
        SubscribeLocalEvent<MedicalBountyRedemptionComponent, RedeemMedicalBountyMessage>(OnRedeem);
        SubscribeLocalEvent<MedicalBountyRedemptionComponent, EntInsertedIntoContainerMessage>(OnContainerChanged);
        SubscribeLocalEvent<MedicalBountyRedemptionComponent, EntRemovedFromContainerMessage>(OnContainerChanged);
        SubscribeLocalEvent<MedicalBountyRedemptionComponent, AfterActivatableUIOpenEvent>(OnOpen);
        SubscribeLocalEvent<MedicalBountyRedemptionComponent, PowerChangedEvent>(OnPowerChanged);
    }

    private void InitializePatient(Entity<MedicalBountyComponent> ent, ref MapInitEvent args)
    {
        if (ent.Comp.MaxBountyValue != null || !TryComp<MobStateComponent>(ent, out var state))
            return;

        var bounty = ent.Comp.Bounty is { } id
            ? _prototypes.Index(id)
            : _random.Pick(_prototypes.EnumeratePrototypes<MedicalBountyPrototype>().ToList());

        ent.Comp.Bounty = bounty.ID;
        var reward = bounty.BaseReward;
        var damage = new DamageSpecifier();
        foreach (var (type, range) in bounty.DamageSets)
        {
            var amount = _random.Next(range.MinDamage, range.MaxDamage + 1);
            damage.DamageDict[type] = amount;
            reward += amount * range.ValuePerPoint;
        }

        // Pirate bodies distribute wounds across limbs. Apply the profile once, after body initialization.
        _damageable.TryChangeDamage(ent.Owner, damage, true, targetPart: TargetBodyPart.All,
            splitDamage: SplitDamageBehavior.SplitEnsureAll, canMiss: false);
        foreach (var (reagent, range) in bounty.Reagents)
        {
            var quantity = _random.Next(range.MinQuantity, range.MaxQuantity + 1);
            var solution = new Solution();
            solution.AddReagent(reagent, quantity);
            if (_bloodstream.TryAddToBloodstream(ent.Owner, solution))
                reward += quantity * range.ValuePerPoint;
        }

        ent.Comp.MaxBountyValue = reward;
        if (!_mobs.IsDead(ent.Owner, state))
            _mobs.ChangeMobState(ent.Owner, MobState.Dead, state);
    }

    private void OnBeforeTraumaInduced(Entity<BodyPartComponent> part, ref BeforeTraumaInducedEvent args)
    {
        // Initial injuries happen between selecting the profile and fixing the payout.
        // StorageFill would leave a severed limb outside the pod when it inserts the patient.
        if (args.TraumaType == TraumaSystem.Dismemberment
            && part.Comp.Body is { } body
            && TryComp<MedicalBountyComponent>(body, out var patient)
            && patient.Bounty != null
            && patient.MaxBountyValue == null)
            args.Cancelled = true;
    }

    private void OnExamined(Entity<MedicalBountyComponent> ent, ref ExaminedEvent args)
    {
        if (args.IsInDetailsRange && ent.Comp.MaxBountyValue is { } reward && !ent.Comp.Redeemed)
            args.PushMarkup(Loc.GetString("medical-bounty-examine", ("amount", reward)));
    }

    private void OnContainerChanged<T>(Entity<MedicalBountyRedemptionComponent> ent, ref T args)
        where T : ContainerModifiedMessage
    {
        if (args.Container.ID != ent.Comp.BodyContainer)
            return;

        _appearance.SetData(ent, MedicalBountyRedemptionVisuals.Full, args.Container.ContainedEntities.Count != 0);
        Refresh(ent);
    }

    private void OnOpen(Entity<MedicalBountyRedemptionComponent> ent, ref AfterActivatableUIOpenEvent args)
    {
        Refresh(ent);
    }

    private void OnPowerChanged(Entity<MedicalBountyRedemptionComponent> ent, ref PowerChangedEvent args)
    {
        if (!args.Powered)
            _ui.CloseUis(ent.Owner);
    }

    private void OnPatientChanged<T>(Entity<MedicalBountyComponent> ent, ref T args)
    {
        if (_containers.TryGetContainingContainer(ent.Owner, out var container) &&
            TryComp<MedicalBountyRedemptionComponent>(container.Owner, out var unit) &&
            _ui.IsUiOpen(container.Owner, Key))
            Refresh((container.Owner, unit));
    }

    private void Refresh(Entity<MedicalBountyRedemptionComponent> ent)
    {
        _ui.SetUiState(ent.Owner, Key, GetQuote(ent, out _));
    }

    // Display and settlement use the same checks. Never accept the client’s price or patient.
    public MedicalBountyRedemptionUIState GetQuote(Entity<MedicalBountyRedemptionComponent> ent,
        out Entity<MedicalBountyComponent> patient)
    {
        patient = default;
        if (!_containers.TryGetContainer(ent.Owner, ent.Comp.BodyContainer, out var slot) ||
            slot.ContainedEntities.Count != 1)
            return new(MedicalBountyRedemptionStatus.NoBody);

        var uid = slot.ContainedEntities[0];
        if (TerminatingOrDeleted(uid) ||
            !TryComp<MedicalBountyComponent>(uid, out var contract) || contract.Redeemed ||
            contract.Bounty is not { } id || contract.MaxBountyValue is not { } payout ||
            !_prototypes.TryIndex(id, out var bounty) ||
            !TryComp<DamageableComponent>(uid, out var damageable) ||
            _contractTargets.IsOccupied(uid))
            return new(MedicalBountyRedemptionStatus.NoBounty);

        if (!_mobs.IsAlive(uid))
            return new(MedicalBountyRedemptionStatus.NotAlive);

        if (damageable.TotalDamage > bounty.MaximumDamageToRedeem)
            return new(MedicalBountyRedemptionStatus.TooDamaged);

        foreach (var (type, amount) in damageable.Damage.DamageDict)
        {
            var penalty = bounty.DamageSets.TryGetValue(type, out var range)
                ? range.PenaltyPerPoint
                : bounty.PenaltyPerOtherPoint;
            payout -= (int) (amount * penalty);
        }

        patient = (uid, contract);
        return new(MedicalBountyRedemptionStatus.Valid, Math.Max(0, payout));
    }

    private void OnRedeem(Entity<MedicalBountyRedemptionComponent> ent, ref RedeemMedicalBountyMessage args)
    {
        var user = args.Actor;
        if (!_ui.IsUiOpen(ent.Owner, Key, user) || !Transform(ent).Anchored ||
            !_power.IsPowered(ent.Owner) || !_interaction.InRangeUnobstructed(user, ent.Owner))
            return;

        var quote = GetQuote(ent, out var patient);
        if (quote.BountyStatus != MedicalBountyRedemptionStatus.Valid)
        {
            _ui.SetUiState(ent.Owner, Key, quote);
            _audio.PlayPvs(ent.Comp.DenySound, ent.Owner);
            return;
        }

        // Reserve the contract before spawning money. QueueDel runs at the end of the tick.
        patient.Comp.Redeemed = true;
        var payout = quote.BountyValue;
        if (payout > 0)
        {
            var cash = _stack.SpawnAtPosition(payout, "Credit", Transform(ent).Coordinates);
            _hands.TryPickupAnyHand(user, cash);

            if (_station.GetOwningStation(ent) is { } station && TryComp<StationBankAccountComponent>(station, out var bank))
            {
                foreach (var (account, fraction) in ent.Comp.TaxAccounts)
                    _cargo.TryAdjustBankAccount((station, bank), account, (int) (payout * fraction));
            }
        }

        _adminLog.Add(LogType.Action, LogImpact.Low,
            $"{ToPrettyString(user):actor} redeemed medical contract for {ToPrettyString(patient):subject} for {payout}.");
        QueueDel(patient.Owner);
        _popup.PopupEntity(Loc.GetString("medical-bounty-redemption-success", ("amount", payout)), ent.Owner, user);
        _audio.PlayPvs(ent.Comp.RedeemSound, ent.Owner);
        Refresh(ent);
    }
}
