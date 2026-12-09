// SPDX-License-Identifier: MIT

using System.Numerics;
using Content.Shared.Buckle.Components;
using Robust.Shared.Timing;

namespace Content.Shared._Pirate.Buckle;

public sealed class StrapSitterRaiseSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private const float PixelsPerTile = 32f;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<StrapSitterRaiseComponent, MoveEvent>(OnStrapMove);
    }

    // Counter-rotate the raise so it stays vertical in the grid frame.
    public Vector2 GetBuckleOffset(Entity<StrapComponent> strap)
    {
        if (!TryComp<StrapSitterRaiseComponent>(strap, out var raise) || raise.Pixels == 0)
            return strap.Comp.BuckleOffset;

        var up = new Vector2(0f, raise.Pixels / PixelsPerTile);
        return strap.Comp.BuckleOffset + (-Transform(strap).LocalRotation).RotateVec(up);
    }

    private void OnStrapMove(Entity<StrapSitterRaiseComponent> ent, ref MoveEvent args)
    {
        // Transforms come from the server state; only update for local (server or predicted) moves.
        if (_timing.ApplyingState ||
            (args.NewRotation == args.OldRotation && !args.ParentChanged) ||
            !TryComp<StrapComponent>(ent, out var strap))
        {
            return;
        }

        var offset = GetBuckleOffset((ent.Owner, strap));
        foreach (var buckled in strap.BuckledEntities)
        {
            var xform = Transform(buckled);
            if (xform.ParentUid == ent.Owner && (xform.LocalPosition - offset).LengthSquared() > 1e-6f)
                _transform.SetLocalPosition(buckled, offset, xform);
        }
    }
}
