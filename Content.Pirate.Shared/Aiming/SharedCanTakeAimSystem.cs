using System.Collections.Generic;
using Content.Pirate.Shared.Aiming.Events;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Popups;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Timing;

namespace Content.Pirate.Shared.Aiming;

public sealed partial class SharedCanTakeAimSystem : EntitySystem
{
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly EntityManager _entMan = default!;
    [Dependency] private readonly SharedGunSystem _gun = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CanTakeAimComponent, AfterInteractEvent>(OnWeaponTakeAim);
        SubscribeLocalEvent<CanTakeAimComponent, OnAimingTargetMoveEvent>(OnAimingTargetMove);
        SubscribeLocalEvent<CanTakeAimComponent, AmmoShotEvent>(OnAmmoShot);
        SubscribeLocalEvent<AimerComponent, MoveEvent>(OnAimerMove);
    }

    private void OnAmmoShot(EntityUid uid, CanTakeAimComponent component, AmmoShotEvent args)
    {
        if (component.User is { } user)
        {
            var ev = new OnAimerShootingEvent(uid, user);
            foreach (var entity in component.AimingAt.ToArray())
            {
                if (HasComp<OnSightComponent>(entity))
                {
                    RaiseLocalEvent(entity, ev);
                }
            }

            component.IsAiming = false;
            component.AimingAt.Clear();
            RemoveAimingGun(user, uid);
            // Dirty(uid, component);
        }
        // TODO: Add damage multiplying
        // foreach (var entity in args.FiredProjectiles)
        // {
        // if (TryComp<ProjectileComponent>(entity, out var projectile))
        // {
        //     var deltaT = (_timing.CurFrame - component.AimStartFrame) * _timing.FramesPerSecondAvg;
        //     Logger.Debug($"Delta T: {deltaT}s");
        //     projectile.Damage *= component.MaxDamageMultiplier * (component.MaxAimTime / deltaT);

        //     Dirty(entity, projectile);
        // }
        // }
    }

    private void OnAimingTargetMove(EntityUid uid, CanTakeAimComponent component, OnAimingTargetMoveEvent args)
    {
        component.IsAiming = false;
        // Dirty(uid, component);
        if (component.User is not { } user)
            return;
        RemoveAimingGun(user, uid);
        if (!TryComp<GunComponent>(uid, out var gunComp))
            return;

        var targetCoords = _transform.ToCoordinates(_transform.GetMapCoordinates(args.Target));
        if (_gun.AttemptShoot(user, (uid, gunComp), targetCoords, args.Target, forcedTarget: args.Target))
            component.NextAimTime = _timing.CurTime + TimeSpan.FromSeconds(component.AimCooldown);
    }

    private void OnAimerMove(EntityUid uid, AimerComponent component, ref MoveEvent args)
    {
        if (args.OnlyRotation)
            return;

        var gunsToRemove = new List<EntityUid>();
        foreach (var gun in component.AimingWith.ToArray())
        {
            if (!TryComp<CanTakeAimComponent>(gun, out var aimComp) ||
                aimComp.User != uid ||
                !aimComp.IsAiming)
            {
                gunsToRemove.Add(gun);
                continue;
            }

            foreach (var target in aimComp.AimingAt.ToArray())
            {
                if (TerminatingOrDeleted(target) || !HasComp<OnSightComponent>(target))
                {
                    aimComp.AimingAt.Remove(target);
                    continue;
                }

                if (_interaction.InRangeUnobstructed(uid, target, aimComp.AimRange))
                    continue;

                aimComp.AimingAt.Remove(target);
                ShowStoppedAimingPopup(uid, target);
                RaiseLocalEvent(target, new OnAimerStopAimEvent(gun, uid));
            }

            if (aimComp.AimingAt.Count == 0)
            {
                aimComp.IsAiming = false;
                gunsToRemove.Add(gun);
            }
        }

        foreach (var gun in gunsToRemove)
        {
            RemoveAimingGun(uid, gun);
        }
    }

    private void ShowStoppedAimingPopup(EntityUid user, EntityUid target)
    {
        if (!TryComp<MetaDataComponent>(user, out var userMetaComp) ||
            !TryComp<MetaDataComponent>(target, out var targetMetaComp))
            return;

        _popup.PopupPredicted(
            Loc.GetString("aiming-stopped",
                ("user", userMetaComp.EntityName),
                ("target", targetMetaComp.EntityName)),
            target,
            target,
            PopupType.Large);
    }

    private void AddAimingGun(EntityUid user, EntityUid gun)
    {
        var aimer = EnsureComp<AimerComponent>(user);
        if (!aimer.AimingWith.Contains(gun))
            aimer.AimingWith.Add(gun);
    }

    private void RemoveAimingGun(EntityUid user, EntityUid gun)
    {
        if (!TryComp<AimerComponent>(user, out var aimer))
            return;
        aimer.AimingWith.Remove(gun);
        if (aimer.AimingWith.Count == 0)
            RemComp<AimerComponent>(user);
    }

    public void OnWeaponTakeAim(EntityUid uid, CanTakeAimComponent component, ref AfterInteractEvent args)
    {
        if (args.Target == null)
            return;
        if (args.Target == args.User)
            return;
        component.User = args.User;
        if (!args.CanReach)
        {
            _popup.PopupClient(Loc.GetString("aiming-out-of-reach"), args.User, PopupType.Medium);
            return;
        }

        if (!HasComp<MobMoverComponent>(args.Target))
            return;
        if (!TryComp<MetaDataComponent>(args.User, out var userMetaComp) ||
            !TryComp<MetaDataComponent>(args.Target, out var targetMetaComp))
            return;
        if (component.IsAiming)
        {
            if (HasComp<OnSightComponent>(args.Target))
            {
                RemComp<OnSightComponent>(args.Target.Value);
                ShowStoppedAimingPopup(args.User, args.Target.Value);
            }

            component.IsAiming = false;
            component.AimingAt.Clear();
            RemoveAimingGun(args.User, uid);
            return;
        }

        if (userMetaComp == null || targetMetaComp == null)
            return;
        if (TryComp<MobStateComponent>(args.Target, out var targetMobState) &&
            targetMobState.CurrentState != MobState.Alive)
            return;
        if (_timing.CurTime < component.NextAimTime)
        {
            var seconds = (int) Math.Ceiling((component.NextAimTime - _timing.CurTime).TotalSeconds);
            _popup.PopupClient(Loc.GetString("cannot-aim-cooldown", ("seconds", seconds)),
                args.User,
                PopupType.Medium);
            return;
        }

        component.AimStartFrame = _timing.CurFrame;
        component.AimTargetCoordinates = _transform.GetMapCoordinates(args.Target.Value);
        if (!component.AimingAt.Contains(args.Target.Value))
            component.AimingAt.Add(args.Target.Value);
        EnsureComponentOnTarget(args.Target.Value, uid, args.User);
        component.IsAiming = true;
        AddAimingGun(args.User, uid);
        _popup.PopupPredicted(
            Loc.GetString("aiming-start",
                ("user", userMetaComp.EntityName),
                ("target", targetMetaComp.EntityName)),
            args.Target.Value,
            args.Target.Value,
            PopupType.LargeCaution);
    }

    private void
        EnsureComponentOnTarget(EntityUid target, EntityUid uid, EntityUid userUid) // uid is uid of gun, not user!!!
    {
        EnsureComp<OnSightComponent>(target, out var onSigthComp);
        if (!onSigthComp.AimedAtWith.Contains(uid))
            onSigthComp.AimedAtWith.Add(uid);

        if (!onSigthComp.AimedAtBy.Contains(userUid))
            onSigthComp.AimedAtBy.Add(userUid);
        // Dirty(target, onSigthComp);
    }
}
