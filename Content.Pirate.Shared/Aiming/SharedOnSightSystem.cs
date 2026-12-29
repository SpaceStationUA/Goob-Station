using System.Collections.Generic;
using Content.Pirate.Shared.Aiming.Events;
using Content.Shared.Alert;
using Content.Shared.Interaction;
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
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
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
        SubscribeLocalEvent<OnSightComponent, PullStoppedMessage>(OnPullStopped);
    }

    private void OnStartup(EntityUid uid, OnSightComponent component, ComponentStartup args)
    {
        if (_proto.TryIndex<AlertPrototype>("OnSightAlert", out var alertProto))
            _alerts.ShowAlert(uid, alertProto);
    }

    private void OnPullStarted(EntityUid uid, OnSightComponent component, PullStartedMessage args)
    {
        component.AimingPuller = component.AimedAtBy.Contains(args.PullerUid) ? args.PullerUid : null;
    }

    private void OnPullStopped(EntityUid uid, OnSightComponent component, PullStoppedMessage args)
    {
        if (component.AimingPuller == args.PullerUid)
            component.AimingPuller = null;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_timing.CurTime < _nextVisibilityCheck)
            return;

        _nextVisibilityCheck = _timing.CurTime + TimeSpan.FromSeconds(VisibilityCheckInterval);

        var drops = new List<(EntityUid Target, EntityUid Gun, EntityUid User)>();
        var query = EntityQueryEnumerator<OnSightComponent>();
        while (query.MoveNext(out var target, out var component))
        {
            foreach (var gun in component.AimedAtWith.ToArray())
            {
                if (!TryComp<CanTakeAimComponent>(gun, out var aimComp) ||
                    aimComp.User is not { } user)
                    continue;

                if (TerminatingOrDeleted(user) ||
                    !_interaction.InRangeUnobstructed(user, target, aimComp.AimRange))
                {
                    drops.Add((target, gun, user));
                }
            }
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

        if (TryComp<PullableComponent>(uid, out var pullComp) && pullComp.BeingPulled && pullComp.Puller is { } puller)
        {
            if (component.AimingPuller == puller || component.AimedAtBy.Contains(puller))
            {
                component.AimingPuller = puller;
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
                !_interaction.InRangeUnobstructed(user, uid, aimComp.AimRange))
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

        foreach (var (gun, user) in triggered)
        {
            RemoveAimer(uid, gun, user);
        }
    }

    public void OnAimerShooting(EntityUid uid, OnSightComponent component, OnAimerShootingEvent args)
    {
        RemoveAimer(uid, component, args.Gun, args.User);
    }

    public void OnAimerStopAim(EntityUid uid, OnSightComponent component, OnAimerStopAimEvent args)
    {
        RemoveAimer(uid, component, args.Gun, args.User);
    }

    private void RemoveAimer(EntityUid uid, EntityUid gun, EntityUid user)
    {
        if (!TryComp<OnSightComponent>(uid, out var component))
            return;

        RemoveAimer(uid, component, gun, user);
    }

    private void RemoveAimer(EntityUid uid, OnSightComponent component, EntityUid gun, EntityUid user)
    {
        component.AimedAtWith.Remove(gun);

        var userStillAiming = false;
        foreach (var remainingGun in component.AimedAtWith)
        {
            if (TryComp<CanTakeAimComponent>(remainingGun, out var aimComp) && aimComp.User == user)
            {
                userStillAiming = true;
                break;
            }
        }

        if (!userStillAiming)
            component.AimedAtBy.Remove(user);

        if (component.AimedAtWith.Count == 0 || component.AimedAtBy.Count == 0)
        {
            if (_proto.TryIndex<AlertPrototype>("OnSightAlert", out var alertProto))
                _alerts.ClearAlert(uid, alertProto);
            RemComp<OnSightComponent>(uid);
        }
    }
}
