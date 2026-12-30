using System.Collections.Generic;
using Content.Pirate.Shared.Aiming.Events;
using Content.Shared.Alert;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Events;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Pirate.Shared.Aiming;

public sealed partial class SharedOnSightSystem : EntitySystem
{
    private const float VisibilityCheckInterval = 0.5f;

    [Dependency] private readonly AlertsSystem _alerts = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly SharedCanTakeAimSystem _canTakeAim = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    private TimeSpan _nextVisibilityCheck;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<OnSightComponent, MoveEvent>(OnMove);
        SubscribeLocalEvent<OnSightComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<OnSightComponent, OnAimerShootingEvent>(OnAimerShooting);
        SubscribeLocalEvent<OnSightComponent, OnAimerStopAimEvent>(OnAimerStopAim);
        SubscribeLocalEvent<OnSightComponent, PullStartedMessage>(OnPullStarted);
        SubscribeLocalEvent<AimedPullerComponent, PullStoppedMessage>(OnAimedPullerStopped);
        SubscribeLocalEvent<CanTakeAimComponent, ComponentShutdown>(OnCanTakeAimShutdown);
    }

    private void OnStartup(EntityUid uid, OnSightComponent component, ComponentStartup args)
    {
        if (_proto.TryIndex<AlertPrototype>("OnSightAlert", out var alertProto))
            _alerts.ShowAlert(uid, alertProto);
    }

    private void OnPullStarted(EntityUid uid, OnSightComponent component, PullStartedMessage args)
    {
        if (args.PulledUid != uid)
            return;

        if (component.AimedAtBy.Contains(args.PullerUid))
        {
            EnsureComp<AimedPullerComponent>(uid).Puller = args.PullerUid;
        }
        else if (TryComp<AimedPullerComponent>(uid, out var aimedPuller) && aimedPuller.Puller != args.PullerUid)
        {
            RemComp<AimedPullerComponent>(uid);
        }
    }

    private void OnAimedPullerStopped(EntityUid uid, AimedPullerComponent component, PullStoppedMessage args)
    {
        if (args.PulledUid == uid && args.PullerUid == component.Puller)
            RemComp<AimedPullerComponent>(uid);
    }

    private void OnCanTakeAimShutdown(EntityUid uid, CanTakeAimComponent component, ComponentShutdown args)
    {
        foreach (var target in component.AimingAt.ToArray())
        {
            if (!TerminatingOrDeleted(target))
                RemoveAimer(target, uid);
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_timing.CurTime < _nextVisibilityCheck)
            return;

        _nextVisibilityCheck = _timing.CurTime + TimeSpan.FromSeconds(VisibilityCheckInterval);

        var drops = new List<(EntityUid Target, EntityUid Gun, EntityUid User)>();
        var invalidTargets = new HashSet<EntityUid>();
        var query = EntityQueryEnumerator<OnSightComponent>();
        while (query.MoveNext(out var target, out var component))
        {
            foreach (var gun in component.AimedAtWith.ToArray())
            {
                if (TerminatingOrDeleted(gun) ||
                    !TryComp<CanTakeAimComponent>(gun, out var aimComp) ||
                    aimComp.User is not { } user)
                {
                    invalidTargets.Add(target);
                    continue;
                }

                if (TerminatingOrDeleted(user) ||
                    !_hands.IsHolding(user, gun) ||
                    !_canTakeAim.IsAimTargetVisible(user, target, aimComp.AimRange))
                {
                    drops.Add((target, gun, user));
                }
            }
        }

        foreach (var target in invalidTargets)
        {
            RemoveInvalidAimers(target);
        }

        foreach (var (target, gun, user) in drops)
        {
            if (HasComp<OnSightComponent>(target))
                _canTakeAim.DropAim(gun, user, target);
        }
    }

    private void OnMove(EntityUid uid, OnSightComponent component, ref MoveEvent args)
    {
        if (args.OnlyRotation)
            return;

        RemoveInvalidAimers(uid, component);
        if (!HasComp<OnSightComponent>(uid))
            return;

        if (TryComp<PullableComponent>(uid, out var pullComp) && pullComp.BeingPulled && pullComp.Puller is { } puller)
        {
            if (TryComp<AimedPullerComponent>(uid, out var aimedPuller) && aimedPuller.Puller == puller)
                return;

            if (component.AimedAtBy.Contains(puller))
            {
                EnsureComp<AimedPullerComponent>(uid).Puller = puller;
                return;
            }
        }

        var targetPosition = _transform.GetMapCoordinates(uid);
        var dropped = new List<(EntityUid Gun, EntityUid User)>();
        var triggered = new List<(EntityUid Gun, EntityUid User)>();
        foreach (var entity in component.AimedAtWith.ToArray())
        {
            if (!TryComp<CanTakeAimComponent>(entity, out var aimComp) ||
                aimComp.AimTargetCoordinates is not { } startPosition ||
                aimComp.User is not { } user)
                continue;

            if (TerminatingOrDeleted(user) ||
                !_hands.IsHolding(user, entity) ||
                !_canTakeAim.IsAimTargetVisible(user, uid, aimComp.AimRange))
            {
                dropped.Add((entity, user));
                continue;
            }

            if (targetPosition.MapId == startPosition.MapId)
            {
                var threshold = aimComp.MoveDistanceThreshold > 0f ? aimComp.MoveDistanceThreshold : 0f;
                var distance = (targetPosition.Position - startPosition.Position).Length();
                if (distance <= 0f || distance < threshold)
                    continue;
            }

            triggered.Add((entity, user));
        }

        foreach (var (gun, user) in dropped)
        {
            if (!HasComp<OnSightComponent>(uid))
                break;
            _canTakeAim.DropAim(gun, user, uid);
        }

        foreach (var (entity, _) in triggered)
        {
            if (!HasComp<OnSightComponent>(uid))
                break;
            var ev = new OnAimingTargetMoveEvent(uid);
            RaiseLocalEvent(entity, ev);
        }

        foreach (var (gun, _) in triggered)
        {
            RemoveAimer(uid, gun);
        }
    }

    public void OnAimerShooting(EntityUid uid, OnSightComponent component, OnAimerShootingEvent args)
    {
        RemoveAimer(uid, component, args.Gun);
    }

    public void OnAimerStopAim(EntityUid uid, OnSightComponent component, OnAimerStopAimEvent args)
    {
        RemoveAimer(uid, component, args.Gun);
    }

    private void RemoveAimer(EntityUid uid, EntityUid gun)
    {
        if (!TryComp<OnSightComponent>(uid, out var component))
            return;

        RemoveAimer(uid, component, gun);
    }

    private void RemoveAimer(EntityUid uid, OnSightComponent component, EntityUid gun)
    {
        component.AimedAtWith.Remove(gun);
        RefreshAimedAtBy(component);
        CleanupIfEmpty(uid, component);
    }

    private void RemoveInvalidAimers(EntityUid uid)
    {
        if (!TryComp<OnSightComponent>(uid, out var component))
            return;

        RemoveInvalidAimers(uid, component);
    }

    private void RemoveInvalidAimers(EntityUid uid, OnSightComponent component)
    {
        var removed = 0;
        for (var i = component.AimedAtWith.Count - 1; i >= 0; i--)
        {
            var gun = component.AimedAtWith[i];
            if (!TerminatingOrDeleted(gun) &&
                TryComp<CanTakeAimComponent>(gun, out var aimComp) &&
                aimComp.User != null)
            {
                continue;
            }

            component.AimedAtWith.RemoveAt(i);
            removed++;
        }

        if (removed == 0)
            return;

        RefreshAimedAtBy(component);
        CleanupIfEmpty(uid, component);
    }

    private void RefreshAimedAtBy(OnSightComponent component)
    {
        component.AimedAtBy.Clear();
        foreach (var remainingGun in component.AimedAtWith)
        {
            if (!TryComp<CanTakeAimComponent>(remainingGun, out var aimComp) ||
                aimComp.User is not { } user ||
                component.AimedAtBy.Contains(user))
                continue;

            component.AimedAtBy.Add(user);
        }
    }

    private void CleanupIfEmpty(EntityUid uid, OnSightComponent component)
    {
        if (component.AimedAtWith.Count != 0 && component.AimedAtBy.Count != 0)
            return;

        if (_proto.TryIndex<AlertPrototype>("OnSightAlert", out var alertProto))
            _alerts.ClearAlert(uid, alertProto);
        RemComp<OnSightComponent>(uid);
    }
}
