using System.Collections.Generic;
using Content.Pirate.Shared.Aiming.Events;
using Content.Shared.Hands;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory.Events;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Pulling.Components;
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
    [Dependency] private readonly SharedGunSystem _gun = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CanTakeAimComponent, AfterInteractEvent>(OnWeaponTakeAim);
        SubscribeLocalEvent<CanTakeAimComponent, OnAimingTargetMoveEvent>(OnAimingTargetMove);
        SubscribeLocalEvent<CanTakeAimComponent, AmmoShotEvent>(OnAmmoShot);
        SubscribeLocalEvent<CanTakeAimComponent, GotUnequippedHandEvent>(OnGunUnequipped);
        SubscribeLocalEvent<CanTakeAimComponent, GotUnequippedEvent>(OnGunUnequippedFromSlot);
        SubscribeLocalEvent<AimerComponent, MoveEvent>(OnAimerMove);
    }

    private void OnAmmoShot(EntityUid uid, CanTakeAimComponent component, AmmoShotEvent args)
    {
        if (component.User is { } user)
        {
            if (component.PendingAimedShot && args.FiredProjectiles.Count > 0)
            {
                component.NextAimTime = _timing.CurTime + TimeSpan.FromSeconds(component.AimCooldown);
                DirtyField(uid, component, nameof(CanTakeAimComponent.NextAimTime));
            }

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
        }

        component.PendingAimedShot = false;
    }

    private void OnGunUnequipped(EntityUid uid, CanTakeAimComponent component, GotUnequippedHandEvent args)
    {
        DropAllAim(uid, component, component.User ?? args.User);
    }

    private void OnGunUnequippedFromSlot(EntityUid uid, CanTakeAimComponent component, GotUnequippedEvent args)
    {
        DropAllAim(uid, component, component.User ?? args.Equipee);
    }

    private void DropAllAim(EntityUid uid, CanTakeAimComponent component, EntityUid user)
    {
        if (!component.IsAiming)
            return;

        foreach (var target in component.AimingAt.ToArray())
        {
            if (HasComp<OnSightComponent>(target))
                DropAim(uid, user, target);
        }

        component.IsAiming = false;
        component.AimingAt.Clear();
        component.User = null;
        RemoveAimingGun(user, uid);
    }

    private void OnAimingTargetMove(EntityUid uid, CanTakeAimComponent component, OnAimingTargetMoveEvent args)
    {
        component.IsAiming = false;
        if (component.User is not { } user)
        {
            component.AimingAt.Clear();
            return;
        }

        RemoveAimingGun(user, uid);
        if (!TryComp<GunComponent>(uid, out var gunComp))
        {
            component.AimingAt.Clear();
            return;
        }

        if (TerminatingOrDeleted(args.Target) ||
            !_hands.IsHolding(user, uid) ||
            (TryComp<MobStateComponent>(args.Target, out var targetMobState) &&
                targetMobState.CurrentState != MobState.Alive) ||
            !IsAimTargetVisible(user, args.Target, component.AimRange))
        {
            DropAim(uid, user, args.Target);
            component.AimingAt.Clear();
            return;
        }

        var targetCoords = _transform.ToCoordinates(_transform.GetMapCoordinates(args.Target));
        component.PendingAimedShot = true;
        _gun.AttemptShoot(user, (uid, gunComp), targetCoords, args.Target, forcedTarget: args.Target);
        component.PendingAimedShot = false;
        component.AimingAt.Clear();
        component.IsAiming = false;

        // An aimed shot is always a single shot; stop any burst continuation from AutoFire.
        if (gunComp.BurstActivated || gunComp.SelectedMode == SelectiveFire.Burst)
        {
            gunComp.BurstActivated = false;
            gunComp.BurstShotsCount = 0;
            DirtyField(uid, gunComp, nameof(GunComponent.BurstActivated));
            DirtyField(uid, gunComp, nameof(GunComponent.BurstShotsCount));
        }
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

                if (_hands.IsHolding(uid, gun) && IsAimTargetVisible(uid, target, aimComp.AimRange))
                    continue;

                DropAim(gun, uid, target);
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

    public void DropAim(EntityUid gun, EntityUid user, EntityUid target)
    {
        if (TryComp<CanTakeAimComponent>(gun, out var aimComp))
        {
            aimComp.AimingAt.Remove(target);
            if (aimComp.AimingAt.Count == 0)
            {
                aimComp.IsAiming = false;
                RemoveAimingGun(user, gun);
            }
        }

        ShowStoppedAimingPopup(user, target);

        if (TerminatingOrDeleted(target))
            return;

        RaiseLocalEvent(target, new OnAimerStopAimEvent(gun, user));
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
            user,
            user,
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
        if (!_hands.IsHolding(args.User, uid))
            return;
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
            var cancelUser = component.User ?? args.User;
            foreach (var target in component.AimingAt.ToArray())
            {
                if (HasComp<OnSightComponent>(target))
                    DropAim(uid, cancelUser, target);
            }

            component.IsAiming = false;
            component.AimingAt.Clear();
            RemoveAimingGun(cancelUser, uid);
            return;
        }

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

        if (!IsAimTargetVisible(args.User, args.Target.Value, component.AimRange))
        {
            _popup.PopupClient(Loc.GetString("aiming-out-of-reach"), args.User, PopupType.Medium);
            return;
        }

        component.User = args.User;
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
        EnsureComp<OnSightComponent>(target, out var onSightComp);
        if (!onSightComp.AimedAtWith.Contains(uid))
            onSightComp.AimedAtWith.Add(uid);

        if (!onSightComp.AimedAtBy.Contains(userUid))
            onSightComp.AimedAtBy.Add(userUid);

        if (TryComp<PullableComponent>(target, out var pullable) && pullable.Puller == userUid)
            EnsureComp<AimedPullerComponent>(target).Puller = userUid;
    }

    public bool IsAimTargetVisible(EntityUid user, EntityUid target, float range)
    {
        if (TerminatingOrDeleted(user) || TerminatingOrDeleted(target))
            return false;

        if (!TryComp<TransformComponent>(user, out var userXform) ||
            !TryComp<TransformComponent>(target, out var targetXform))
            return false;

        // Bypass InRangeOverrideEvent so telekinesis interaction reach cannot substitute for line of sight.
        return _interaction.InRangeUnobstructed(
            (user, userXform),
            (target, targetXform),
            targetXform.Coordinates,
            targetXform.LocalRotation,
            range);
    }
}
