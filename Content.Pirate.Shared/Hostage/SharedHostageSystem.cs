using Content.Goobstation.Shared.Emoting.Surrender;
using Content.Goobstation.Shared.Execution;
using Content.Shared._Pirate.Hostage;
using Content.Shared.CombatMode.Pacification;
using Content.Shared.Database;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Verbs;
using Content.Shared.ActionBlocker;
using Content.Shared.Alert;
using Content.Shared.Damage.Components;
using Content.Shared.DoAfter;
using Content.Shared.Execution;
using Content.Shared.Humanoid;
using Content.Shared.IdentityManagement;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Timing;

namespace Content.Pirate.Shared.Hostage;

public sealed partial class SharedHostageSystem : EntitySystem
{
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly ActionBlockerSystem _actionBlocker = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private IGameTiming _timing = default!;

    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;

    public const float MinDistance = 1.5f;
    public const int HostagingTime = 5;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ExecutionComponent, GetVerbsEvent<UtilityVerb>>((uid, _, args) => AddVerb(uid, args));
        SubscribeLocalEvent<GunComponent, GetVerbsEvent<UtilityVerb>>((uid, _, args) => AddVerb(uid, args));
        SubscribeLocalEvent<HostageTakerComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshMovementSpeed);
    }

    private void AddVerb(EntityUid weapon, GetVerbsEvent<UtilityVerb> args)
    {
        if (args.Hands == null || args.Using != weapon || !args.CanAccess || !args.CanInteract
            || !CanHostage(args.User, args.Target, weapon))
            return;

        args.Verbs.Add(new UtilityVerb
        {
            Act = () => TryTakeHostage(args.User, args.Target, weapon),
            Impact = LogImpact.High,
            Text = Loc.GetString("hostage-take-verb-name"),
            Message = Loc.GetString("hostage-take-verb-message"),
        });
    }

    public void TryTakeHostage(EntityUid taker, EntityUid victim, EntityUid gun)
    {
        if (!_timing.IsFirstTimePredicted)
            return;

        if (!CanHostage(taker, victim, gun))
            return;

        _popup.PopupPredicted(Loc.GetString("hostage-popup-taking-external", ("attacker", Identity.Entity(taker, EntityManager)), ("victim", Identity.Entity(victim, EntityManager))), victim, taker, type: PopupType.LargeCaution);

        _doAfter.TryStartDoAfter(
            new DoAfterArgs(EntityManager, taker, HasComp<SurrenderingComponent>(victim) ? 0 : HostagingTime,
                new StartTakeHostageDoAfterEvent(), victim, target: victim, used: gun)
            {
                NeedHand = true,
                BreakOnDropItem = true,
                BreakOnDamage = true,
                BreakOnMove = true,
                MovementThreshold = 0.1f,
            });
    }

    private void OnRefreshMovementSpeed(Entity<HostageTakerComponent> entity, ref RefreshMovementSpeedModifiersEvent ev)
    {
        ev.ModifySpeed(entity.Comp.MovementSpeedMod);
    }

    public bool CanHostage(EntityUid taker, EntityUid victim, EntityUid gun)
    {
        return taker != victim
            && !TerminatingOrDeleted(taker) && !TerminatingOrDeleted(victim) && !TerminatingOrDeleted(gun)
            && !HasComp<HostageComponent>(victim) && !HasComp<HostageTakerComponent>(victim)
            && !HasComp<HostageTakerComponent>(taker) && !HasComp<HostageComponent>(taker)
            && (HasComp<ExecutionComponent>(gun) || HasComp<GunComponent>(gun))
            && !HasComp<GunExecutionBlacklistComponent>(gun) && !HasComp<PacifismAllowedGunComponent>(gun)
            && _hands.IsHolding(taker, gun)
            && HasComp<DamageableComponent>(victim) && HasComp<HumanoidAppearanceComponent>(victim)
            && TryComp<MobStateComponent>(victim, out var mobState) && mobState.CurrentState == MobState.Alive
            && _actionBlocker.CanAttack(taker, victim) && _actionBlocker.CanInteract(taker, victim)
            && _interaction.InRangeUnobstructed(taker, victim, MinDistance);
    }
}
