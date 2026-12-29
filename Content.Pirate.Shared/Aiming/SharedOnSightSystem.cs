using System.Collections.Generic;
using Content.Pirate.Shared.Aiming.Events;
using Content.Shared.Alert;
using Content.Shared.Movement.Pulling.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Prototypes;

namespace Content.Pirate.Shared.Aiming;

public sealed partial class SharedOnSightSystem : EntitySystem
{
    [Dependency] private readonly AlertsSystem _alerts = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<OnSightComponent, MoveEvent>(OnMove);
        SubscribeLocalEvent<OnSightComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<OnSightComponent, OnAimerShootingEvent>(OnAimerShooting);
    }

    private void OnStartup(EntityUid uid, OnSightComponent component, ComponentStartup args)
    {
        if (_proto.TryIndex<AlertPrototype>("OnSightAlert", out var alertProto))
            _alerts.ShowAlert(uid, alertProto);
    }

    private void OnMove(EntityUid uid, OnSightComponent component, ref MoveEvent args)
    {
        if (args.OnlyRotation)
            return;

        if (TryComp<PullableComponent>(uid, out var pullComp) && pullComp.BeingPulled && pullComp.Puller != null)
        {
            foreach (var entity in component.AimedAtBy)
            {
                if (entity == pullComp.Puller.Value)
                    return;
            }
        }

        var targetPosition = _transform.GetMapCoordinates(uid);
        var triggered = new List<EntityUid>();
        foreach (var entity in component.AimedAtWith.ToArray())
        {
            if (!TryComp<CanTakeAimComponent>(entity, out var aimComp) ||
                aimComp.AimTargetCoordinates is not { } startPosition)
                continue;

            if (targetPosition.MapId != startPosition.MapId)
            {
                triggered.Add(entity);
                continue;
            }

            var threshold = aimComp.MoveDistanceThreshold > 0f ? aimComp.MoveDistanceThreshold : 0f;
            var distance = (targetPosition.Position - startPosition.Position).Length();
            if (distance <= 0f || distance < threshold)
                continue;

            triggered.Add(entity);
        }

        if (triggered.Count == 0)
            return;

        foreach (var entity in triggered)
        {
            var ev = new OnAimingTargetMoveEvent(uid);
            RaiseLocalEvent(entity, ev);
        }

        if (!TryComp<OnSightComponent>(uid, out var sight))
            return;

        foreach (var gun in triggered)
        {
            sight.AimedAtWith.Remove(gun);
            if (TryComp<CanTakeAimComponent>(gun, out var aimComp) && aimComp.User is { } user)
                sight.AimedAtBy.Remove(user);
        }

        if (sight.AimedAtWith.Count == 0 || sight.AimedAtBy.Count == 0)
        {
            if (_proto.TryIndex<AlertPrototype>("OnSightAlert", out var alertProto))
                _alerts.ClearAlert(uid, alertProto);
            RemComp<OnSightComponent>(uid);
        }
    }

    public void OnAimerShooting(EntityUid uid, OnSightComponent component, OnAimerShootingEvent args)
    {
        foreach (var entity in component.AimedAtWith.ToArray())
        {
            if (entity == args.Gun)
            {
                component.AimedAtWith.Remove(entity);
                break;
            }
        }

        foreach (var entity in component.AimedAtBy.ToArray())
        {
            if (entity == args.User)
            {
                component.AimedAtBy.Remove(entity);
                break;
            }
        }

        if (component.AimedAtWith.Count == 0 || component.AimedAtBy.Count == 0)
        {
            if (_proto.TryIndex<AlertPrototype>("OnSightAlert", out var alertProto))
                _alerts.ClearAlert(uid, alertProto);
            RemComp<OnSightComponent>(uid);
        }
    }
}
