// SPDX-License-Identifier: AGPL-3.0-or-later
// Ported from ProjectOmu/OmuStation #2289.

using System.Numerics;
using Content.Server.Power.EntitySystems;
using Content.Shared.Atmos.Components;
using Content.Shared.CombatMode;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Server._Pirate.Arcade;

public sealed class PolybiusPullSystem : EntitySystem
{
    [Dependency] private readonly SharedCombatModeSystem _combatMode = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly PowerReceiverSystem _power = default!;
    [Dependency] private readonly RotateToFaceSystem _rotateToFace = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;

    private readonly HashSet<Entity<MobStateComponent>> _nearby = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<PolybiusPullComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var pull, out var xform))
        {
            if (!xform.Anchored || !_power.IsPowered(uid))
                continue;

            var front = xform.LocalRotation.GetCardinalDir().ToIntVec();
            var cabinetPos = _transform.GetWorldPosition(xform);
            var screenCoords = xform.Coordinates.Offset(new Vector2(front.X, front.Y) * 0.5f);
            var screenPos = _transform.ToMapCoordinates(screenCoords).Position;
            var faceDir = screenPos - cabinetPos;

            _nearby.Clear();
            _lookup.GetEntitiesInRange(xform.Coordinates, pull.Range, _nearby, LookupFlags.Uncontained);
            foreach (var mob in _nearby)
            {
                // Pirate releases players immediately when moving or fighting, without changing their controls.
                if (!TryComp<InputMoverComponent>(mob, out var mover) || mover.HasDirectionalMovement
                    || _mobState.IsIncapacitated(mob, mob.Comp)
                    || _combatMode.IsInCombatMode(mob)
                    || !TryComp<PhysicsComponent>(mob, out var physics)
                    || TryComp<MovedByPressureComponent>(mob, out var pressure) && !pressure.Enabled)
                    continue;

                var mobTransform = Transform(mob);
                var pos = _transform.GetWorldPosition(mobTransform);
                var fromCabinet = pos - cabinetPos;
                if (mobTransform.GridUid != xform.GridUid
                    || fromCabinet.LengthSquared() > pull.Range * pull.Range
                    || Vector2.Dot(fromCabinet, faceDir) < 0.25f
                    || !_interaction.InRangeUnobstructed(mob.Owner, uid, pull.Range))
                    continue;

                _rotateToFace.TryFaceCoordinates(mob, cabinetPos);
                var toward = screenPos - pos;
                if (toward.LengthSquared() < 0.01f)
                    continue;

                var impulse = Vector2.Normalize(toward) * pull.Acceleration * physics.Mass * frameTime;
                _physics.ApplyLinearImpulse(mob, impulse, body: physics);
            }
        }
    }
}
