// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate port of AdventureTimeSS14/space_station_ADT, Inconnu Arena (8393b608).

using System.Numerics;
using Content.Shared._Pirate.ArenaConsole;
using Content.Shared._Pirate.ArenaConsole.Components;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client._Pirate.ArenaConsole;

public sealed class ADTArenaTvSystem : EntitySystem
{
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;


    private const float PixelsPerTile = 32f;
    private const float RenderDistance = 16f;

    private readonly Dictionary<EntityUid, TvView> _views = new();
    private readonly List<EntityUid> _stale = new();

    private ADTArenaTvOverlay _overlay = default!;

    public IReadOnlyDictionary<EntityUid, TvView> Views => _views;

    public override void Initialize()
    {
        base.Initialize();

        _overlay = new ADTArenaTvOverlay(EntityManager, _timing, this);
        _overlays.AddOverlay(_overlay);

        SubscribeLocalEvent<ADTArenaTvComponent, ComponentShutdown>(OnTvShutdown);
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _overlays.RemoveOverlay(_overlay);

        foreach (var view in _views.Values)
        {
            view.Viewport.Dispose();
        }

        _views.Clear();
    }

    private void OnTvShutdown(Entity<ADTArenaTvComponent> ent, ref ComponentShutdown args)
    {
        if (_views.Remove(ent.Owner, out var view))
            view.Viewport.Dispose();
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var local = _player.LocalEntity;
        var localPos = local != null ? _transform.GetMapCoordinates(local.Value) : default;
        var now = _timing.RealTime;

        foreach (var uid in _views.Keys)
        {
            _stale.Add(uid);
        }

        var query = EntityQueryEnumerator<ADTArenaTvComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var tv, out var xform))
        {
            if (tv.Screen != ADTArenaTvScreen.Live || tv.Camera is not { } camera ||
                !TryComp<TransformComponent>(camera, out var cameraXform) || cameraXform.MapID == MapId.Nullspace)
                continue;

            if (local == null || xform.MapID != localPos.MapId)
                continue;

            if (!_transform.GetMapCoordinates(uid, xform).InRange(localPos, RenderDistance))
                continue;

            _stale.Remove(uid);

            if (!_views.TryGetValue(uid, out var view) || view.Size != tv.RenderSize)
            {
                view?.Viewport.Dispose();

                var viewport = _clyde.CreateViewport(tv.RenderSize, new TextureSampleParameters
                {
                    Filter = false,
                }, "arena-tv");

                view = new TvView(viewport, tv.RenderSize);
                _views[uid] = view;
            }

            // Only refresh the small preview when a viewport actually drew this TV.
            if (!view.Requested || now < view.NextRender)
                continue;

            view.Requested = false;
            view.NextRender = now + TimeSpan.FromSeconds(1f / Math.Max(1f, tv.RenderRate));

            var zoomX = tv.CameraView.X * PixelsPerTile / tv.RenderSize.X;
            var zoomY = tv.CameraView.Y * PixelsPerTile / tv.RenderSize.Y;
            var zoom = Math.Max(zoomX, zoomY);

            view.Eye.Position = _transform.GetMapCoordinates(cameraXform);
            view.Eye.Zoom = new Vector2(zoom, zoom);
            view.Viewport.Eye = view.Eye;
            view.Viewport.Render();
            view.Ready = true;
        }

        foreach (var uid in _stale)
        {
            if (_views.Remove(uid, out var view))
                view.Viewport.Dispose();
        }

        _stale.Clear();
    }

    public sealed class TvView
    {
        public readonly IClydeViewport Viewport;
        public readonly Vector2i Size;
        public readonly Robust.Shared.Graphics.Eye Eye = new()
        {
            DrawFov = false,
            DrawLight = false,
        };

        public bool Requested;
        public TimeSpan NextRender;
        public bool Ready;

        public TvView(IClydeViewport viewport, Vector2i size)
        {
            Viewport = viewport;
            Size = size;
        }
    }
}
