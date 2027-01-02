// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Client.Light;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Client._Pirate.Light;

public sealed class StarlightOverlay : Overlay
{
    public override OverlaySpace Space => OverlaySpace.BeforeLighting;

    [Dependency] private readonly IOverlayManager _overlay = default!;

    private readonly IEntityManager _entManager;
    private readonly StarlightSystem _starlight;
    private readonly SharedMapSystem _maps;
    private readonly SharedTransformSystem _xform;

    private List<Entity<MapGridComponent>> _grids = new();

    public StarlightOverlay(IEntityManager entManager, StarlightSystem starlight)
    {
        IoCManager.InjectDependencies(this);

        _entManager = entManager;
        _starlight = starlight;
        _maps = entManager.System<SharedMapSystem>();
        _xform = entManager.System<SharedTransformSystem>();

        // Render before tile emissions and blur.
        ZIndex = RoofOverlay.ContentZIndex;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (args.Viewport.Eye is not { } eye || !_starlight.IsStarlit(args.MapUid))
            return;

        var (color, strength) = _starlight.GetStarlight(args.MapUid);

        if (strength <= 0f)
            return;

        var viewport = args.Viewport;
        var handle = args.WorldHandle;
        var lightOverlay = _overlay.GetOverlay<BeforeLightTargetOverlay>();
        var bounds = lightOverlay.EnlargedBounds;
        var lightRes = lightOverlay.GetCachedForViewport(viewport);
        var target = lightRes.EnlargedLightTarget;
        var starlight = new Color(color.R * strength, color.G * strength, color.B * strength);

        _grids.Clear();
        _maps.FindGridsIntersecting(args.MapId, bounds, ref _grids, approx: true);

        var lightScale = BeforeLightTargetOverlay.GetScale(viewport);
        var scale = viewport.RenderScale / (Vector2.One / lightScale);

        handle.RenderInRenderTarget(target,
            () =>
            {
                var invMatrix = target.GetWorldToLocalMatrix(eye, scale);

                handle.SetTransform(invMatrix);
                handle.DrawRect(bounds, starlight);

                foreach (var grid in _grids)
                {
                    handle.SetTransform(Matrix3x2.Multiply(_xform.GetWorldMatrix(grid.Owner), invMatrix));

                    var localBounds = _xform.GetInvWorldMatrix(grid.Owner).TransformBox(bounds);
                    var tileSize = grid.Comp.TileSize;
                    var tiles = _maps.GetLocalTilesIntersecting(grid.Owner, grid.Comp, localBounds);
                    var opaque = new OpaqueTileRun(tileSize);

                    while (tiles.MoveNext(out var tile))
                    {
                        var light = _starlight.GetTileLight(grid, tile, starlight, strength);
                        if (opaque.Append(tile.GridIndices, light is null) is { } blocked)
                            handle.DrawRect(blocked, Color.Black);

                        if (light is not { } tint || tint == starlight)
                            continue;

                        var box = Box2.FromDimensions((Vector2) tile.GridIndices * tileSize, new Vector2(tileSize, tileSize));
                        handle.DrawRect(box, tint);
                    }

                    if (opaque.Flush() is { } last)
                        handle.DrawRect(last, Color.Black);
                }

                handle.SetTransform(Matrix3x2.Identity);
            }, lightOverlay.BeginDraw(lightRes, args.MapUid));
    }

    // The map enumerator advances along local Y and skips empty tiles. Only join exact neighbours.
    internal struct OpaqueTileRun(float tileSize)
    {
        private Vector2i _start;
        private int _height;

        public Box2? Append(Vector2i tile, bool opaque)
        {
            if (opaque && _height > 0 && tile.X == _start.X && tile.Y == _start.Y + _height)
            {
                _height++;
                return null;
            }

            var previous = Flush();
            if (opaque)
            {
                _start = tile;
                _height = 1;
            }

            return previous;
        }

        public Box2? Flush()
        {
            if (_height == 0)
                return null;

            var box = Box2.FromDimensions((Vector2) _start * tileSize, new Vector2(tileSize, _height * tileSize));
            _height = 0;
            return box;
        }
    }
}
