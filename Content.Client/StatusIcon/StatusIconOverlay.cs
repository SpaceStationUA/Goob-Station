// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Client._Pirate.Photo; // Pirate: camera
using Content.Client._Pirate.ZLevels.Core; // Pirate: multiz
using Content.Shared.Ghost;
using Content.Shared.StatusIcon;
using Content.Shared.StatusIcon.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Enums;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client.StatusIcon;

public sealed class StatusIconOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> UnshadedShader = "unshaded";

    [Dependency] private readonly IEntityManager _entity = default!;
    [Dependency] private readonly IPrototypeManager _prototype = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPlayerManager _player = default!;

    private readonly SpriteSystem _sprite;
    private readonly TransformSystem _transform;
    private readonly StatusIconSystem _statusIcon;
    private readonly PhotoCaptureFilterSystem _photoCaptureFilter; // Pirate: camera
    private readonly CEClientZLevelsSystem _zLevels; // Pirate: multiz
    private readonly ShaderInstance _unshadedShader;
    private readonly EntityQuery<TransformComponent> _xformQuery;
    private readonly Dictionary<EntityUid, List<StatusIconData>> _statusIconCache = new();
    private readonly Stack<List<StatusIconData>> _statusIconPool = new();
    private GameTick _cachedTick;
    private EntityUid? _cachedViewer;
    private bool _cachedViewerIsGhost;
    private bool _cacheInitialized;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    public int LastPreparedEntityCount { get; private set; }

    internal StatusIconOverlay()
    {
        IoCManager.InjectDependencies(this);

        _sprite = _entity.System<SpriteSystem>();
        _transform = _entity.System<TransformSystem>();
        _statusIcon = _entity.System<StatusIconSystem>();
        _photoCaptureFilter = _entity.System<PhotoCaptureFilterSystem>(); // Pirate: camera
        _zLevels = _entity.System<CEClientZLevelsSystem>(); // Pirate: multiz
        _unshadedShader = _prototype.Index(UnshadedShader).Instance();
        _xformQuery = _entity.GetEntityQuery<TransformComponent>();
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (_photoCaptureFilter.IsSuppressedForEye(args.Viewport.Eye, PhotoCaptureSuppressionMask.StatusIndicators)) // Pirate: camera
            return;

        CollectAndDrawIcons(args.WorldHandle, args.MapId, args.WorldAABB, args.Viewport.Eye);
    }

    /// <summary>
    /// Runs the exact production status-icon scan/cache/visibility/sort path without GPU draw calls.
    /// Returns the number of icons considered for entities in view.
    /// </summary>
    public int PrepareIconsForBenchmark(MapId mapId, Box2 worldAabb, IEye eye)
    {
        return CollectAndDrawIcons(null, mapId, worldAabb, eye);
    }

    private int CollectAndDrawIcons(DrawingHandleWorld? handle, MapId mapId, Box2 worldAabb, IEye? eye)
    {
        Angle eyeRot = eye?.Rotation ?? default;
        var viewer = _player.LocalSession?.AttachedEntity;
        var viewerIsGhost = _entity.HasComponent<GhostComponent>(viewer);
        InvalidateCacheIfNeeded(viewer, viewerIsGhost);

        Angle elevationRotation = eyeRot * -1; // Pirate: multiz
        var scaleMatrix = Matrix3Helpers.CreateScale(new Vector2(1, 1));
        var rotationMatrix = Matrix3Helpers.CreateRotation(-eyeRot);
        var curTime = _timing.RealTime;
        var entityCount = 0;
        var iconCount = 0;

        var query = _entity.AllEntityQueryEnumerator<StatusIconComponent, SpriteComponent, TransformComponent, MetaDataComponent>();
        while (query.MoveNext(out var uid, out var comp, out var sprite, out var xform, out var meta))
        {
            if (xform.MapID != mapId || !sprite.Visible)
                continue;

            var bounds = comp.Bounds ?? _sprite.GetLocalBounds((uid, sprite));

            var elevationOffset = _zLevels.GetRenderScreenOffset(uid); // Pirate: multiz
            var elevationWorldOffset = elevationRotation.RotateVec(elevationOffset); // Pirate: multiz
            var worldPos = _transform.GetWorldPosition(xform, _xformQuery) + elevationWorldOffset; // Pirate: multiz
            var layoutOffset = sprite.Offset - elevationOffset; // Pirate: multiz

            if (!bounds.Translated(worldPos).Intersects(worldAabb))
                continue;

            var icons = GetOrCreateIcons(uid, meta);
            if (icons.Count == 0)
                continue;

            entityCount++;
            iconCount += icons.Count;

            var worldMatrix = Matrix3Helpers.CreateTranslation(worldPos);
            var scaledWorld = Matrix3x2.Multiply(scaleMatrix, worldMatrix);
            var matty = Matrix3x2.Multiply(rotationMatrix, scaledWorld);
            handle?.SetTransform(matty);

            var countL = 0;
            var countR = 0;
            var accOffsetL = 0;
            var accOffsetR = 0;
            var maxIconHeight = bounds.Height * EyeManager.PixelsPerMeter;

            foreach (var proto in icons)
            {
                if (!_statusIcon.IsVisible((uid, meta), proto, viewer, viewerIsGhost))
                    continue;

                var texture = _sprite.GetFrame(proto.Icon, curTime);

                float yOffset;
                float xOffset;

                // the icons are ordered left to right, top to bottom.
                // extra icons that don't fit are just cut off.
                if (proto.LocationPreference == StatusIconLocationPreference.Left ||
                    proto.LocationPreference == StatusIconLocationPreference.None && countL <= countR)
                {
                    if (accOffsetL + texture.Height > maxIconHeight)
                        break;
                    if (proto.Layer == StatusIconLayer.Base)
                    {
                        accOffsetL += texture.Height;
                        countL++;
                    }
                    yOffset = (bounds.Height + layoutOffset.Y) / 2f - (float) (accOffsetL - proto.Offset) / EyeManager.PixelsPerMeter; // Pirate: multiz
                    xOffset = -(bounds.Width + layoutOffset.X) / 2f; // Pirate: multiz
                }
                else
                {
                    if (accOffsetR + texture.Height > maxIconHeight)
                        break;
                    if (proto.Layer == StatusIconLayer.Base)
                    {
                        accOffsetR += texture.Height;
                        countR++;
                    }
                    yOffset = (bounds.Height + layoutOffset.Y) / 2f - (float) (accOffsetR - proto.Offset) / EyeManager.PixelsPerMeter; // Pirate: multiz
                    xOffset = (bounds.Width + layoutOffset.X) / 2f - (float) texture.Width / EyeManager.PixelsPerMeter; // Pirate: multiz
                }

                if (handle == null)
                    continue;

                if (proto.IsShaded)
                    handle.UseShader(null);
                else
                    handle.UseShader(_unshadedShader);

                var position = new Vector2(xOffset, yOffset);
                handle.DrawTexture(texture, position, proto.Color); // Goobstation, added proto.color
            }

            if (handle != null)
            {
                handle.UseShader(null);
                handle.SetTransform(Matrix3x2.Identity);
            }
        }

        LastPreparedEntityCount = entityCount;
        return iconCount;
    }

    private void InvalidateCacheIfNeeded(EntityUid? viewer, bool viewerIsGhost)
    {
        if (_cacheInitialized &&
            _cachedTick == _timing.CurTick &&
            _cachedViewer == viewer &&
            _cachedViewerIsGhost == viewerIsGhost)
        {
            return;
        }

        foreach (var list in _statusIconCache.Values)
        {
            list.Clear();
            _statusIconPool.Push(list);
        }

        _statusIconCache.Clear();
        _cachedTick = _timing.CurTick;
        _cachedViewer = viewer;
        _cachedViewerIsGhost = viewerIsGhost;
        _cacheInitialized = true;
    }

    private List<StatusIconData> GetOrCreateIcons(EntityUid uid, MetaDataComponent meta)
    {
        if (_statusIconCache.TryGetValue(uid, out var icons))
            return icons;

        icons = _statusIconPool.Count > 0 ? _statusIconPool.Pop() : new List<StatusIconData>();
        _statusIcon.GetStatusIcons(uid, icons, meta);
        icons.Sort();
        _statusIconCache[uid] = icons;
        return icons;
    }
}
