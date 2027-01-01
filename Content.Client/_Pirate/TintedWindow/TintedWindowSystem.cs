// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.TintedWindow;
using Robust.Client.Graphics;

namespace Content.Client._Pirate.TintedWindow;

public sealed class TintedWindowSystem : EntitySystem
{
    [Dependency] private readonly IEyeManager _eyes = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly OccluderSystem _occluder = default!;

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        // The active camera can be on a different side of the window than its operator.
        var eye = _eyes.CurrentEye;
        if (!eye.DrawFov)
            return;

        var viewer = eye.Position;
        var query = EntityQueryEnumerator<TintedWindowComponent, OccluderComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var window, out var occluder, out var xform))
        {
            if (xform.MapID != viewer.MapId)
                continue;

            var (position, rotation) = _transform.GetWorldPositionRotation(xform);
            var blocked = TintedWindowVisibility.BlocksView(window, position, rotation, viewer.Position);
            _occluder.SetEnabled(uid, blocked, occluder);
        }
    }
}
