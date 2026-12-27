// SPDX-FileCopyrightText: 2025 _kote
// SPDX-License-Identifier: AGPL-3.0-only
// Adapted from AdventureTimeSS14/space_station_ADT#2315.

using System.Numerics;
using Content.Goobstation.Common.DoAfter;
using Content.Shared._Pirate.ArmWrestling;
using Content.Shared._Pirate.Input;
using Content.Shared.ActionBlocker;
using Content.Shared.CombatMode;
using Content.Shared.Damage.Components;
using Content.Shared.Mobs;
using Content.Shared.Movement.Events;
using Content.Shared.Shuttles.Components;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Robust.Shared.Input.Binding;
using Robust.Shared.Player;

namespace Content.Shared._Pirate.Posing;

public abstract class SharedPosingSystem : EntitySystem
{
    [Dependency] private readonly StandingStateSystem _standing = default!;
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly SharedCombatModeSystem _combat = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PosingComponent, UpdateCanMoveEvent>(OnUpdateCanMove);
        SubscribeLocalEvent<PosingComponent, DownedEvent>(OnDowned);
        SubscribeLocalEvent<PosingComponent, MobStateChangedEvent>(OnMobStateChanged);
        SubscribeLocalEvent<PosingComponent, CombatModeToggledEvent>(OnCombatMode);
        SubscribeLocalEvent<PosingComponent, PlayerDetachedEvent>(OnDetached);

        CommandBinds.Builder
            .Bind(PosingKeyFunctions.TogglePosing, InputCmdHandler.FromDelegate(session =>
            {
                if (session?.AttachedEntity is { } user)
                    TogglePosing(user);
            }, handle: false))
            .Bind(PosingKeyFunctions.PosingOffsetRight, Adjust(new Vector2(0.05f, 0)))
            .Bind(PosingKeyFunctions.PosingOffsetLeft, Adjust(new Vector2(-0.05f, 0)))
            .Bind(PosingKeyFunctions.PosingOffsetUp, Adjust(new Vector2(0, 0.05f)))
            .Bind(PosingKeyFunctions.PosingOffsetDown, Adjust(new Vector2(0, -0.05f)))
            .Bind(PosingKeyFunctions.PosingRotatePositive, Adjust(Vector2.Zero, -5))
            .Bind(PosingKeyFunctions.PosingRotateNegative, Adjust(Vector2.Zero, 5))
            .Register<SharedPosingSystem>();
    }

    public override void Shutdown()
    {
        CommandBinds.Unregister<SharedPosingSystem>();
        base.Shutdown();
    }

    private InputCmdHandler Adjust(Vector2 offset, float degrees = 0)
        => InputCmdHandler.FromDelegate(session =>
        {
            if (session?.AttachedEntity is { } user)
                AdjustPose(user, offset, degrees);
        }, handle: false);

    private void TogglePosing(EntityUid user)
    {
        if (!TryComp<PosingComponent>(user, out var pose))
            return;

        if (!pose.Posing && !CanStartPosing(user))
            return;

        SetPosing((user, pose), !pose.Posing);
    }

    // Pirate: entering a pose requires standing and exclusive use of the movement controls.
    private bool CanStartPosing(EntityUid user)
        => _blocker.CanConsciouslyPerformAction(user) &&
           !_standing.IsDown(user) &&
           !HasComp<StunnedComponent>(user) &&
           (!TryComp<StaminaComponent>(user, out var stamina) || !stamina.Critical) &&
           !_combat.IsInCombatMode(user) &&
           !HasComp<ArmWrestlerComponent>(user) &&
           !HasComp<PilotComponent>(user);

    private void AdjustPose(EntityUid user, Vector2 offset, float degrees)
    {
        if (!TryComp<PosingComponent>(user, out var pose) || !pose.Posing)
            return;

        var nextOffset = Vector2.Clamp(pose.CurrentOffset + offset, -pose.OffsetLimits, pose.OffsetLimits);
        var nextAngle = Angle.FromDegrees(Math.Clamp(pose.CurrentAngle.Degrees + degrees, -pose.AngleLimits, pose.AngleLimits));
        if (nextOffset == pose.CurrentOffset && nextAngle == pose.CurrentAngle)
            return;

        pose.CurrentOffset = nextOffset;
        pose.CurrentAngle = nextAngle;
        Dirty(user, pose);
    }

    private void SetPosing(Entity<PosingComponent> ent, bool value)
    {
        if (ent.Comp.Posing == value)
            return;

        ent.Comp.Posing = value;
        ent.Comp.CurrentAngle = Angle.Zero;
        ent.Comp.CurrentOffset = Vector2.Zero;
        _blocker.UpdateCanMove(ent.Owner);
        Dirty(ent);
    }

    private void OnUpdateCanMove(EntityUid uid, PosingComponent pose, UpdateCanMoveEvent args)
    {
        if (pose.Posing)
            args.Cancel();
    }

    private void OnDowned(EntityUid uid, PosingComponent pose, DownedEvent args)
        => SetPosing((uid, pose), false);

    private void OnMobStateChanged(Entity<PosingComponent> ent, ref MobStateChangedEvent args)
        => SetPosing(ent, false);

    private void OnCombatMode(Entity<PosingComponent> ent, ref CombatModeToggledEvent args)
    {
        if (args.Activated)
            SetPosing(ent, false);
    }

    private void OnDetached(EntityUid uid, PosingComponent pose, PlayerDetachedEvent args)
        => SetPosing((uid, pose), false);
}
