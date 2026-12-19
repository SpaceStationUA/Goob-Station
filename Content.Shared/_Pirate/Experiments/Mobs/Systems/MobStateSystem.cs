// SPDX-License-Identifier: MIT

using Content.Shared.Alert;
using Content.Shared.Interaction.Events;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Pulling.Events;
using Content.Shared.Speech;
using Content.Shared.Standing;
using Content.Shared.Strip.Components;
using Content.Shared.Stunnable;
using Content.Shared.Throwing;

// ReSharper disable  CheckNamespace
namespace Content.Shared.Mobs.Systems;

public partial class MobStateSystem : EntitySystem
{
    [Dependency] private AlertsSystem _alerts = default!;
    [Dependency] private readonly SharedStunSystem _stun = default!;
    private void InitializeSoftCritical()
    {
        SubscribeLocalEvent<MobStateComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshMovementSpeed);
        SubscribeLocalEvent<MobStateComponent, StandUpAttemptEvent>(StandUpAttemptEvent);
        SubscribeLocalEvent<MobStateComponent, AttemptStopPullingEvent>(OnSoftCriticalPull);
    }

    private void OnSoftCriticalPull(Entity<MobStateComponent> ent, ref AttemptStopPullingEvent args)
    {
        if (args.User == ent.Owner && IsSoftCritical(ent))
            args.Cancelled = true;
    }

    /// <summary>
    ///  Check if a Mob is in Soft Critical
    /// </summary>
    /// <param name="target">Target Entity</param>
    /// <param name="component">The MobState component owned by the target</param>
    /// <returns>If the entity is Critical</returns>
    public bool IsSoftCritical(EntityUid target, MobStateComponent? component = null)
    {
        if (!_mobStateQuery.Resolve(target, ref component, false))
            return false;
        return component.CurrentState == MobState.SoftCritical;
    }

    private void OnRefreshMovementSpeed(Entity<MobStateComponent> ent,
        ref RefreshMovementSpeedModifiersEvent args)
    {
        if(ent.Comp.CurrentState !=  MobState.SoftCritical)
            return;
        args.ModifySpeed(0.5f, 0.5f);
    }


    private void StandUpAttemptEvent(Entity<MobStateComponent> ent, ref StandUpAttemptEvent args)
    {
        if (args.Cancelled || !IsSoftCritical(ent))
            return;

        args.Cancelled = true;
        args.Autostand = false;
    }

    private bool PirateOnStateExitSubscribers(EntityUid target, MobStateComponent component, MobState state)
    {
        if (state != MobState.SoftCritical)
            return false;

        // Pirate: release soft-critical knockdown before Alive entry, retaining any active knockdown timer.
        if (TryComp<KnockedDownComponent>(target, out var knockedDown))
        {
            _stun.SetAutoStand((target, knockedDown), true);
            if (knockedDown.NextUpdate <= _timing.CurTime)
                RemComp<KnockedDownComponent>(target);
        }
        return true;
    }

    private bool PirateStateEnteredSubscribers(EntityUid target, MobStateComponent component, MobState state)
    {
        if (state != MobState.SoftCritical) return false;
        _standing.Down(target);
        EnsureComp<KnockedDownComponent>(target);
        _alerts.ShowAlert(target, SharedStunSystem.KnockdownAlert);
        _appearance.SetData(target, MobStateVisuals.State, MobState.Critical);
        return true;
    }

    private void PirateOnGettingStripped(EntityUid target, MobStateComponent component, BeforeGettingStrippedEvent args)
    {
        if (IsSoftCritical(target, component))
            args.Multiplier /= 2;
    }

    private bool PirateCheckAct(EntityUid target, MobStateComponent component, CancellableEntityEventArgs args)
    {
        if (!IsSoftCritical(target, component))
            return false;

        switch (args)
        {
            case AttackAttemptEvent:
            case ThrowAttemptEvent:
            case StandAttemptEvent:
            case StartPullAttemptEvent:
                args.Cancel();
                break;
        }
        return true;
    }


}
