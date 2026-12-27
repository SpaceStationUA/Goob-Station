// SPDX-License-Identifier: AGPL-3.0-or-later
// Adapted from Starlight #7886. Pirate creates towing joints on the server.

using Content.Goobstation.Common.BlockTeleport;
using Content.Shared._Pirate.Towing;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Teleportation.Components;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Shared.Teleportation.Systems;

public abstract partial class SharedPortalSystem
{
    [Dependency] private readonly SharedPhysicsSystem _towPhysics = default!;
    [Dependency] private readonly SharedJointSystem _towJoints = default!;

    private bool ServerMovesTow(EntityUid subject)
        => HasComp<TiedComponent>(subject) || HasComp<JointRelayTargetComponent>(subject);

    private bool SkipTowContact(EntityUid portal, EntityUid subject)
    {
        if (_netMan.IsClient && ServerMovesTow(subject))
            return true;

        if (!TryComp<TiedComponent>(subject, out var tied) || tied.AttachedTo is not { } partner)
            return false;

        // The other endpoint may already have taken both through this portal during the same tick.
        return HasComp<PortalTimeoutComponent>(partner) ||
               Transform(portal).MapID != Transform(subject).MapID ||
               !_towPhysics.GetWorldAABB(portal).Intersects(_towPhysics.GetWorldAABB(subject));
    }

    protected virtual void DetachCarriedHooks(EntityUid subject) { }

    protected virtual bool CanPlaceTow(EntityUid portal, EntityCoordinates landing)
        => !_lookup.AnyEntitiesIntersecting(_transform.ToMapCoordinates(landing), LookupFlags.Static);

    private void ReleasePulls(EntityUid subject)
    {
        DetachCarriedHooks(subject);
        if (TryComp<PullableComponent>(subject, out var pullable) && pullable.BeingPulled)
            _pulling.TryStopPull(subject, pullable, ignoreGrab: true);

        if (TryComp<PullerComponent>(subject, out var puller) && puller.Pulling is { } pulled &&
            TryComp<PullableComponent>(pulled, out var target))
            _pulling.TryStopPull(pulled, target, ignoreGrab: true);
    }

    private void TeleportTowPartner(EntityUid portal, EntityUid subject, EntityCoordinates target)
    {
        if (!TryComp<TiedComponent>(subject, out var tied) || tied.AttachedTo is not { } other ||
            tied.Joint is not { } joint)
            return;

        var destination = _transform.ToMapCoordinates(target);
        if (TerminatingOrDeleted(other) || !TryComp<TransformComponent>(other, out var xform) ||
            xform.Anchored || (xform.ParentUid != xform.GridUid && xform.ParentUid != xform.MapUid) ||
            xform.MapID != destination.MapId || xform.MapID != Transform(subject).MapID)
        {
            _towJoints.RemoveJoint(joint);
            return;
        }

        var ev = new TeleportAttemptEvent(false);
        RaiseLocalEvent(other, ref ev);
        if (ev.Cancelled)
        {
            _towJoints.RemoveJoint(joint);
            return;
        }

        var offset = _transform.GetWorldPosition(xform) - _transform.GetWorldPosition(subject);
        var position = new MapCoordinates(destination.Position + offset, destination.MapId);
        var coords = _transform.ToCoordinates(target.EntityId, position);
        if (!CanPlaceTow(portal, coords))
        {
            _towJoints.RemoveJoint(joint);
            return;
        }

        ReleasePulls(other);
        LogTeleport(portal, other, xform.Coordinates, coords);
        _transform.SetCoordinates(other, coords);
        _transform.AttachToGridOrMap(other, xform);
    }
}
