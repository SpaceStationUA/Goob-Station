// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Shared.Interaction;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Dynamics.Joints;

namespace Content.Shared.Weapons.Misc;

public abstract partial class SharedGrapplingGunSystem
{
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    private bool IsReelPathBlocked(EntityUid gun, EntityUid? holder, DistanceJoint joint)
    {
        var from = Transform(gun);
        if (!TryComp<TransformComponent>(joint.GetOther(gun), out var hook) || from.MapID != hook.MapID)
            return true;

        var origin = _transform.GetWorldPosition(from);
        var delta = _transform.GetWorldPosition(hook) - origin;
        var length = delta.Length();
        if (length <= joint.MinLength)
            return false;

        // Check the holder's centre and both sides of the path, up to the rope's minimum length.
        const float clearance = 0.35f;
        var direction = delta / length;
        var side = new Vector2(-direction.Y, direction.X) * clearance;
        var travel = length - joint.MinLength + clearance;
        const int mask = (int) SharedInteractionSystem.InRangeUnobstructedMask;
        return _physics.IntersectRay(from.MapID, new CollisionRay(origin, direction, mask), travel, holder).Any() ||
            _physics.IntersectRay(from.MapID, new CollisionRay(origin + side, direction, mask), travel, holder).Any() ||
            _physics.IntersectRay(from.MapID, new CollisionRay(origin - side, direction, mask), travel, holder).Any();
    }
}
