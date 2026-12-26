// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Medical;
using Content.Server.Medical.Components;
using Content.Server.Popups;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared._Shitmed.Damage;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Components;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Systems;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction;
using Content.Shared.MedicalScanner;
using Content.Shared.Verbs;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Bitrunning;

[RegisterComponent]
public sealed partial class PirateBitrunningHealthStationComponent : Component
{
    public int Charge = 100;
    public TimeSpan NextCharge;
}

/// <summary>Nova Sector N-URSEI station. Biomass regenerates on demand without a per-frame timer.</summary>
public sealed partial class PirateBitrunningScenarioMedicalSystem : EntitySystem
{
    [Dependency] private readonly WoundSystem _wounds = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly HealthAnalyzerSystem _health = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateBitrunningHealthStationComponent, ExaminedEvent>(OnExamine);
        SubscribeLocalEvent<PirateBitrunningHealthStationComponent, ActivateInWorldEvent>(OnScan);
        SubscribeLocalEvent<PirateBitrunningHealthStationComponent, GetVerbsEvent<InteractionVerb>>(OnVerbs);
        SubscribeLocalEvent<PirateBitrunningHealthStationComponent, InteractUsingEvent>(OnRefill);
        SubscribeLocalEvent<PirateBitrunningHealthStationComponent, PirateBitrunningScenarioTreatmentEvent>(OnTreatment);
    }

    private int Charge(PirateBitrunningHealthStationComponent station)
    {
        if (station.Charge < 100 && station.NextCharge <= _timing.CurTime)
        {
            var steps = 1 + (int) ((_timing.CurTime - station.NextCharge).TotalSeconds / 5);
            station.Charge = Math.Min(100, station.Charge + steps * 10);
            station.NextCharge += TimeSpan.FromSeconds(steps * 5);
        }

        return station.Charge;
    }

    private void OnExamine(Entity<PirateBitrunningHealthStationComponent> ent, ref ExaminedEvent args)
    {
        if (args.IsInDetailsRange)
            args.PushMarkup(Loc.GetString("pirate-bitrunning-health-charge", ("charge", Charge(ent.Comp))));
    }

    private void OnScan(Entity<PirateBitrunningHealthStationComponent> ent, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex || !TryComp<HealthAnalyzerComponent>(ent, out var scanner) ||
            !HasComp<DamageableComponent>(args.User))
            return;

        args.Handled = true;
        _ui.OpenUi(ent.Owner, HealthAnalyzerUiKey.Key, args.User);
        _health.BeginAnalyzingEntity((ent.Owner, scanner), args.User);
    }

    private void OnVerbs(Entity<PirateBitrunningHealthStationComponent> ent, ref GetVerbsEvent<InteractionVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || args.Hands == null || !HasComp<DamageableComponent>(args.User))
            return;

        var user = args.User;
        args.Verbs.Add(new InteractionVerb
        {
            Text = Loc.GetString("pirate-bitrunning-health-damage"),
            Act = () => Start(ent, user, PirateBitrunningTreatment.Damage),
        });
        args.Verbs.Add(new InteractionVerb
        {
            Text = Loc.GetString("pirate-bitrunning-health-wound"),
            Act = () => Start(ent, user, PirateBitrunningTreatment.Wound),
        });
    }

    private void OnRefill(Entity<PirateBitrunningHealthStationComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !IsEmptyPen(args.Used))
            return;

        args.Handled = true;
        Start(ent, args.User, PirateBitrunningTreatment.Refill, args.Used);
    }

    private bool IsEmptyPen(EntityUid pen)
    {
        return MetaData(pen).EntityPrototype?.ID is "EmergencyMedipen" or "AntiPoisonMedipen" or "CombatMedipen"
            && _solutions.TryGetSolution(pen, "pen", out _, out var solution)
            && solution.Volume == FixedPoint2.Zero;
    }

    private static int Cost(PirateBitrunningTreatment treatment) => treatment switch
    {
        PirateBitrunningTreatment.Wound => 20,
        PirateBitrunningTreatment.Damage => 15,
        _ => 10,
    };

    private void Start(Entity<PirateBitrunningHealthStationComponent> ent, EntityUid user,
        PirateBitrunningTreatment treatment, EntityUid? pen = null)
    {
        if (Charge(ent.Comp) < Cost(treatment))
        {
            _popup.PopupEntity(Loc.GetString("pirate-bitrunning-health-empty"), ent.Owner, user);
            return;
        }

        var seconds = treatment switch
        {
            PirateBitrunningTreatment.Wound => 5,
            PirateBitrunningTreatment.Damage => 2.5,
            _ => 2,
        };
        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, TimeSpan.FromSeconds(seconds),
            new PirateBitrunningScenarioTreatmentEvent { Treatment = treatment }, ent, target: ent, used: pen)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
            BlockDuplicate = true,
        });
    }

    private void OnTreatment(Entity<PirateBitrunningHealthStationComponent> ent, ref PirateBitrunningScenarioTreatmentEvent args)
    {
        if (args.Handled || args.Cancelled || Charge(ent.Comp) < Cost(args.Treatment))
            return;

        args.Handled = true;
        if (args.Treatment == PirateBitrunningTreatment.Refill)
        {
            if (args.Used is not { } pen || !IsEmptyPen(pen) ||
                MetaData(pen).EntityPrototype is not { } prototype ||
                !prototype.TryComp<SolutionContainerManagerComponent>(out var manager, EntityManager.ComponentFactory) ||
                !_solutions.TryGetSolution(manager, "pen", out var initial) ||
                !_solutions.TryGetSolution(pen, "pen", out var container) ||
                !_solutions.TryAddSolution(container.Value, initial.Clone()))
                return;
        }
        else if (args.Treatment == PirateBitrunningTreatment.Wound)
        {
            if (!TreatWound(args.User))
                return;
        }
        else
        {
            if (!TryComp<DamageableComponent>(args.User, out var damage) || damage.TotalDamage <= FixedPoint2.Zero)
                return;

            var heal = new DamageSpecifier();
            foreach (var (type, value) in damage.Damage.DamageDict)
            {
                if (value > 0)
                    heal.DamageDict[type] = -value / 2f;
            }

            if (!_damage.TryChangeDamage(args.User, heal, out var applied, ignoreResistances: true,
                    interruptsDoAfters: false, targetPart: TargetBodyPart.All, splitDamage: SplitDamageBehavior.SplitEnsureAll)
                || applied.GetTotal() >= 0)
                return;
        }

        if (ent.Comp.Charge == 100)
            ent.Comp.NextCharge = _timing.CurTime + TimeSpan.FromSeconds(5);

        ent.Comp.Charge -= Cost(args.Treatment);
        _popup.PopupEntity(Loc.GetString("pirate-bitrunning-health-charge", ("charge", ent.Comp.Charge)), ent.Owner, args.User);
    }

    private bool TreatWound(EntityUid patient)
    {
        if (!_wounds.TryGetAllOwnerWounds(patient, out var wounds))
            return false;

        foreach (var (uid, wound) in wounds)
        {
            // Active bleeding blocks wound healing. Treat the affected part first and respect trauma limits.
            var part = wound.HoldingWoundable;
            var stoppedBleeding = TryComp<BleedInflicterComponent>(uid, out var bleed) && bleed.IsBleeding &&
                                  _wounds.TryHaltAllBleeding(part);
            if (_wounds.TryHealWoundsOnWoundable(part, wound.WoundSeverityPoint, wound.DamageType, out _) ||
                stoppedBleeding)
                return true;
        }

        return false;
    }
}
