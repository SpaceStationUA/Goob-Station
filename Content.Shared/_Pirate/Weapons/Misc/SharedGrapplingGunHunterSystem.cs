// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Numerics;
using Content.Shared._Pirate.Weapons.Ranged.Components;
using Content.Shared.ActionBlocker;
using Content.Shared.CombatMode;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Hands;
using Content.Shared.Hands.Components;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Misc;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Wieldable;
using Robust.Shared.Audio.Systems;
using Robust.Shared.GameStates;
using Robust.Shared.Network;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Dynamics.Joints;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;

namespace Content.Shared._Pirate.Weapons.Misc;

public abstract class SharedGrapplingGunHunterSystem : EntitySystem
{
    [Dependency] protected readonly IGameTiming Timing = default!;
    [Dependency] private readonly INetManager _netManager = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedJointSystem _joints = default!;
    [Dependency] private readonly SharedGunSystem _gun = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;

    public const string GrapplingJoint = "pirate-hunter-grappling";

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<GrapplingGunHunterComponent, GunShotEvent>(OnGunShot);
        SubscribeLocalEvent<GrapplingGunHunterComponent, ActivateInWorldEvent>(OnGunActivate);
        SubscribeLocalEvent<GrapplingGunHunterComponent, HandDeselectedEvent>(OnGunDeselected);
        SubscribeLocalEvent<GrapplingGunHunterComponent, GotUnequippedHandEvent>(OnGunGotUnequipped);
        SubscribeLocalEvent<GrapplingGunHunterComponent, ItemUnwieldedEvent>(OnGunUnwielded);
        SubscribeLocalEvent<GrapplingGunHunterComponent, JointRemovedEvent>(OnGunJointRemoved);
        SubscribeLocalEvent<GrapplingGunHunterComponent, ComponentShutdown>(OnGunShutdown);

        SubscribeLocalEvent<GrapplingHookHunterComponent, ProjectileEmbedEvent>(OnHookEmbed);
        SubscribeLocalEvent<GrapplingHookHunterComponent, ComponentShutdown>(OnHookShutdown);

        SubscribeLocalEvent<GrapplingHookedHunterComponent, DidEquipHandEvent>(OnHookedEquipHand);

        SubscribeAllEvent<RequestGrapplingHunterReelMessage>(OnGrapplingReel);

        // Attempts include linking a teleporter and failed activations. Watch actual movement
        // instead, including the other endpoint of a swap that receives no attempt event.
        if (_netManager.IsServer)
        {
            SubscribeLocalEvent<HandsComponent, MoveEvent>(OnHolderMove);
            SubscribeLocalEvent<GrapplingHookHunterComponent, MoveEvent>(OnHookMove);
            SubscribeLocalEvent<GrapplingHookedHunterComponent, MoveEvent>(OnTargetMove);
        }

        SubscribeLocalEvent<GrapplingGunHunterComponent, AfterAutoHandleStateEvent>(OnGunHandleState);
    }

    private bool Displaced(in MoveEvent args)
    {
        if (args.OnlyRotation || !args.OldPosition.EntityId.IsValid() || !args.NewPosition.EntityId.IsValid())
            return false;

        // Compare in the same frame on moving grids. Allow normal travel and contact
        // corrections during a physics step, including fast projectiles crossing a tile.
        if (_physics.EffectiveCurTime == null)
            return !_transform.InRange(args.OldPosition, args.NewPosition, 0.05f);

        const float margin = 0.5f;
        if (_transform.InRange(args.OldPosition, args.NewPosition, margin))
            return false;

        var travel = TryComp<PhysicsComponent>(args.Sender, out var body)
            ? body.LinearVelocity.Length() * (float) Timing.TickPeriod.TotalSeconds
            : 0f;

        return !_transform.InRange(args.OldPosition, args.NewPosition, travel + margin);
    }

    private void OnHolderMove(Entity<HandsComponent> ent, ref MoveEvent args)
    {
        if (!Displaced(args))
            return;

        foreach (var held in _hands.EnumerateHeld((ent.Owner, ent.Comp)))
        {
            if (TryComp<GrapplingGunHunterComponent>(held, out var gun))
                ReturnHook((held, gun), null);
        }
    }

    private void OnHookMove(Entity<GrapplingHookHunterComponent> ent, ref MoveEvent args)
    {
        // Embedding attaches the projectile to a body before ProjectileEmbedEvent.
        if (ent.Comp.Gun != null && ent.Comp.Target == null &&
            !HasComp<MobStateComponent>(args.NewPosition.EntityId) && Displaced(args))
            ReleaseProjectile(ent);
    }

    private void OnTargetMove(Entity<GrapplingHookedHunterComponent> ent, ref MoveEvent args)
    {
        if (Displaced(args) && ent.Comp.Gun is { } gun && TryComp<GrapplingGunHunterComponent>(gun, out var comp) &&
            comp.HookedTarget == ent.Owner)
            ReturnHook((gun, comp), null);
    }

    private void OnGunHandleState(Entity<GrapplingGunHunterComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        var component = ent.Comp;

        if (!component.Reeling && component.Stream != null)
            component.Stream = _audio.Stop(component.Stream);
    }

    private void OnGunShot(Entity<GrapplingGunHunterComponent> entity, ref GunShotEvent args)
    {
        var (uid, component) = entity;

        foreach (var (shotUid, _) in args.Ammo)
        {
            if (shotUid is null || !TryComp<GrapplingHookHunterComponent>(shotUid, out var hook))
                continue;

            component.Projectile = shotUid.Value;
            component.HookedTarget = null;
            component.Reeling = false;

            hook.Gun = uid;
            hook.Shooter = args.User;
            hook.Target = null;
            Dirty(shotUid.Value, hook);

            var visuals = EnsureComp<JointVisualsComponent>(shotUid.Value);
            visuals.Sprite = component.RopeSprite;
            visuals.OffsetA = new Vector2(0f, 0.5f);
            visuals.Target = uid;
            Dirty(shotUid.Value, visuals);
        }

        component.Stream = _audio.Stop(component.Stream);

        TryComp<AppearanceComponent>(uid, out var appearance);
        _appearance.SetData(uid, SharedTetherGunSystem.TetherVisualsStatus.Key, false, appearance);

        Dirty(uid, component);
    }

    private void OnGunActivate(Entity<GrapplingGunHunterComponent> entity, ref ActivateInWorldEvent args)
    {
        var (uid, component) = entity;

        if (!Timing.IsFirstTimePredicted || args.Handled || !args.Complex || component.Projectile is not { })
            return;

        _audio.PlayPredicted(component.CycleSound, uid, args.User);
        ReturnHook(entity, args.User);
        args.Handled = true;
    }

    private void OnGunDeselected(Entity<GrapplingGunHunterComponent> entity, ref HandDeselectedEvent args)
    {
        SetReeling(entity, false, args.User);
    }

    private void OnGunGotUnequipped(Entity<GrapplingGunHunterComponent> entity, ref GotUnequippedHandEvent args)
        => ReturnHook(entity, args.User);

    private void OnGunUnwielded(Entity<GrapplingGunHunterComponent> entity, ref ItemUnwieldedEvent args)
    {
        if (entity.Comp.RequireWieldedHands)
            ReturnHook(entity, args.User);
    }

    private void OnGunJointRemoved(Entity<GrapplingGunHunterComponent> entity, ref JointRemovedEvent args)
    {
        if (args.Joint.ID == GrapplingJoint)
            ReturnHook(entity, null);
    }

    private void OnGunShutdown(Entity<GrapplingGunHunterComponent> entity, ref ComponentShutdown args)
        => ReturnHook(entity, null, false);

    private void OnHookEmbed(Entity<GrapplingHookHunterComponent> entity, ref ProjectileEmbedEvent args)
    {
        var (uid, component) = entity;

        if (component.Gun is not { } gun || !TryComp(gun, out GrapplingGunHunterComponent? gunComp))
            return;

        if (component.Target != null || gunComp.Projectile != uid)
            return;

        if (args.Embedded == component.Shooter ||
            !HasComp<MobStateComponent>(args.Embedded) ||
            !TryComp<PhysicsComponent>(args.Embedded, out var physics) ||
            (physics.BodyType & (BodyType.Dynamic | BodyType.KinematicController)) == 0 ||
            TryComp<GrapplingHookedHunterComponent>(args.Embedded, out var existing) &&
            existing.Hook is { } otherHook && !TerminatingOrDeleted(otherHook))
        {
            ReturnHook((gun, gunComp), null);
            return;
        }

        var gunXform = Transform(gun);
        var targetXform = Transform(args.Embedded);

        if (gunXform.MapID != targetXform.MapID)
        {
            ReturnHook((gun, gunComp), null);
            return;
        }

        var distance = Vector2.Distance(
            _transform.GetMapCoordinates(gun, gunXform).Position,
            _transform.GetMapCoordinates(args.Embedded, targetXform).Position);

        if (distance > gunComp.MaxRange || distance < gunComp.MinRange)
        {
            ReturnHook((gun, gunComp), null);
            return;
        }

        component.Target = args.Embedded;
        Dirty(uid, component);
        gunComp.HookedTarget = args.Embedded;
        Dirty(gun, gunComp);

        var hooked = EnsureComp<GrapplingHookedHunterComponent>(args.Embedded);
        hooked.Gun = gun;
        hooked.Hook = uid;
        Dirty(args.Embedded, hooked);

        var joint = _joints.CreateDistanceJoint(gun, args.Embedded, anchorA: new Vector2(0f, 0.5f), id: GrapplingJoint);
        joint.MinLength = gunComp.JointMinLength;
        var maxLength = MathF.Min(gunComp.MaxRange, MathF.Max(gunComp.JointMinLength, distance + gunComp.JointSlack));
        joint.MaxLength = maxLength;
        joint.Length = maxLength;
        joint.Stiffness = 1f;

        if (TryComp<JointComponent>(gun, out var jointComp))
            Dirty(gun, jointComp);
    }

    private void OnHookShutdown(Entity<GrapplingHookHunterComponent> entity, ref ComponentShutdown args)
        => ReleaseProjectile(entity);

    private void ReleaseProjectile(Entity<GrapplingHookHunterComponent> entity)
    {
        var (uid, component) = entity;

        if (component.Gun is not { } gun || !TryComp(gun, out GrapplingGunHunterComponent? gunComp))
            return;

        if (gunComp.Projectile != uid)
            return;

        ReturnHook((gun, gunComp), null);
    }

    private void OnHookedEquipHand(Entity<GrapplingHookedHunterComponent> entity, ref DidEquipHandEvent args)
    {
        if (entity.Comp.Gun == args.Equipped && TryComp<GrapplingGunHunterComponent>(args.Equipped, out var gun))
            ReturnHook((args.Equipped, gun), args.User);
    }

    protected bool CanReel(EntityUid shooter, EntityUid gun, GrapplingGunHunterComponent grappling, DistanceJoint joint)
    {
        if (grappling.HookedTarget is not { } target || !TryComp<TransformComponent>(target, out var targetXform))
            return false;

        var limit = grappling.StopLength + grappling.PullStopTolerance;
        var from = Transform(gun);
        return joint.MaxLength > limit && from.MapID == targetXform.MapID &&
            Vector2.DistanceSquared(_transform.GetWorldPosition(from), _transform.GetWorldPosition(targetXform)) > limit * limit &&
            _blocker.CanInteract(shooter, gun) && _blocker.CanUseHeldEntity(shooter, gun) &&
            _interaction.InRangeUnobstructed(shooter, target, grappling.MaxRange + grappling.JointSlack);
    }

    private void OnGrapplingReel(RequestGrapplingHunterReelMessage msg, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } player)
            return;

        if (!_hands.TryGetActiveItem(player, out var activeItem) ||
            !TryComp<GrapplingGunHunterComponent>(activeItem, out var grappling))
        {
            return;
        }

        if (grappling.Projectile == null || grappling.HookedTarget == null)
            return;

        if (msg.Reeling &&
            (!TryComp<CombatModeComponent>(player, out var combatMode) ||
             !combatMode.IsInCombatMode ||
             !TryComp<JointComponent>(activeItem, out var joints) ||
             !joints.GetJoints.TryGetValue(GrapplingJoint, out var joint) ||
             joint is not DistanceJoint distance || !CanReel(player, activeItem.Value, grappling, distance)))
        {
            return;
        }

        SetReeling((activeItem.Value, grappling), msg.Reeling, player);
    }

    private void SetReeling(Entity<GrapplingGunHunterComponent> entity, bool value, EntityUid? user)
    {
        var (uid, component) = entity;

        if (component.Reeling == value)
            return;

        if (value)
        {
            if (Timing.IsFirstTimePredicted)
                component.Stream = _audio.PlayPredicted(component.ReelSound, uid, user)?.Entity;
        }
        else
        {
            if (Timing.IsFirstTimePredicted)
                component.Stream = _audio.Stop(component.Stream);
        }

        component.Reeling = value;
        Dirty(uid, component);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<GrapplingGunHunterComponent>();

        while (query.MoveNext(out var uid, out var component))
        {
            if (component.Projectile is not { } projectile)
                continue;

            var endpoint = component.HookedTarget ?? projectile;
            if (!TryComp<TransformComponent>(endpoint, out var targetXform) || !Exists(projectile) ||
                Transform(uid).MapID != targetXform.MapID)
            {
                if (_netManager.IsServer)
                    ReturnHook((uid, component), null);
                continue;
            }

            // Keep checking the span while latched even when the reel is idle.
            var range = component.MaxRange + (component.HookedTarget == null ? 0f : component.JointSlack);
            if (Vector2.DistanceSquared(_transform.GetWorldPosition(uid), _transform.GetWorldPosition(targetXform)) >
                range * range)
            {
                if (_netManager.IsServer)
                    ReturnHook((uid, component), null);
                continue;
            }

            if (component.HookedTarget == null)
                continue;

            if (!TryComp<JointComponent>(uid, out var jointComp) ||
                !jointComp.GetJoints.TryGetValue(GrapplingJoint, out var joint) ||
                joint is not DistanceJoint distanceJoint)
            {
                if (_netManager.IsServer)
                    ReturnHook((uid, component), null);
                continue;
            }

            if (!component.Reeling)
                continue;

            if (jointComp.Relay is not { } shooter ||
                !TryComp<CombatModeComponent>(shooter, out var mode) || !mode.IsInCombatMode ||
                !CanReel(shooter, uid, component, distanceJoint))
            {
                SetReeling((uid, component), false, null);
                continue;
            }

            var stopLength = component.StopLength;
            distanceJoint.MaxLength = MathF.Max(stopLength, distanceJoint.MaxLength - component.ReelRate * frameTime);
            distanceJoint.Length = MathF.Min(distanceJoint.MaxLength, distanceJoint.Length);

            _physics.WakeBody(joint.BodyAUid);
            _physics.WakeBody(joint.BodyBUid);
            _physics.WakeBody(shooter);

            Dirty(uid, jointComp);

            if (distanceJoint.MaxLength <= stopLength + component.PullStopTolerance)
            {
                SetReeling((uid, component), false, null);
            }
        }
    }

    private void ReturnHook(Entity<GrapplingGunHunterComponent> entity, EntityUid? user, bool restoreAmmo = true)
    {
        var (uid, component) = entity;
        if (component.Projectile is not { } projectile)
            return;

        // Clear both ends before removing the joint. JointRemovedEvent can re-enter this method.
        var target = component.HookedTarget;
        component.Projectile = null;
        component.HookedTarget = null;
        SetReeling(entity, false, user);
        Dirty(uid, component);

        if (TryComp<JointComponent>(uid, out var joints) && joints.GetJoints.ContainsKey(GrapplingJoint))
            _joints.RemoveJoint(uid, GrapplingJoint);

        if (target is { } targetUid && TryComp<GrapplingHookedHunterComponent>(targetUid, out var hooked) &&
            hooked.Gun == uid)
        {
            hooked.Gun = null;
            hooked.Hook = null;
            RemCompDeferred<GrapplingHookedHunterComponent>(targetUid);
        }

        if (_netManager.IsServer && !TerminatingOrDeleted(projectile))
            QueueDel(projectile);

        if (restoreAmmo && !TerminatingOrDeleted(uid))
        {
            _appearance.SetData(uid, SharedTetherGunSystem.TetherVisualsStatus.Key, true);
            _gun.ChangeBasicEntityAmmoCount(uid, 1);
        }
    }

    [Serializable, NetSerializable]
    protected sealed class RequestGrapplingHunterReelMessage : EntityEventArgs
    {
        public bool Reeling;

        public RequestGrapplingHunterReelMessage(bool reeling)
        {
            Reeling = reeling;
        }
    }
}
