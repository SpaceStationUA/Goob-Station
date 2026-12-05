// SPDX-License-Identifier: MIT
// Copyright (c) AndrewFenriz, Codubreku, EmoGarbage404 (space-wizards/space-station-14#45966)

using System.Linq;
using System.Numerics;
using Content.Goobstation.Shared.Vehicles;
using Content.Shared._Pirate.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Coordinates;
using Content.Shared.Tag;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Prototypes;
using DrawDepth = Content.Shared.DrawDepth.DrawDepth;

namespace Content.Client._Pirate.Buckle;

public sealed class StrapOverlaySystem : EntitySystem
{
    [Dependency] private AppearanceSystem _appearance = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private TagSystem _tag = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private static readonly ProtoId<TagPrototype> ChairTag = "Chair";
    private static readonly EntProtoId DefaultProxyPrototype = "StrapOverlayVisual";

    private const string AnchorKey = "pirate-strap-sort-anchor";
    private const float PixelsPerTile = 32f;

    // Avoid a sorting tie with the sitter.
    private const float SortEpsilon = 0.001f;

    private readonly Dictionary<EntityUid, Proxy> _proxies = new();
    private readonly List<EntityUid> _toRemove = new();

    // A view rotation can make an occupied seat need a proxy.
    private readonly HashSet<EntityUid> _occupied = new();
    private readonly List<EntityUid> _occupiedScratch = new();
    private Angle? _lastEyeRotation;

    private sealed class Proxy(EntityUid uid, bool northCover)
    {
        public readonly EntityUid Uid = uid;
        public readonly bool NorthCover = northCover;
        public readonly List<ArtLayer> Art = new();
    }

    private sealed class ArtLayer(int index, RSI.State state, Vector2 offset, float scaleY)
    {
        public readonly int Index = index;
        public readonly RSI.State State = state;
        public readonly Vector2 Offset = offset;
        public readonly float ScaleY = scaleY;
        public RsiDirection? Direction;
        public int Cut = -1;
    }

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<StrapComponent, AppearanceChangeEvent>(OnStrapAppearanceChange);
        SubscribeLocalEvent<StrapComponent, MoveEvent>(OnStrapMove);
    }

    public override void Shutdown()
    {
        base.Shutdown();

        foreach (var proxy in _proxies.Values)
        {
            QueueDel(proxy.Uid);
        }

        _proxies.Clear();
        _occupied.Clear();
    }

    private void OnStrapAppearanceChange(Entity<StrapComponent> ent, ref AppearanceChangeEvent args)
    {
        UpdateProxy(ent, args.Component, rebuild: true);
    }

    private void OnStrapMove(Entity<StrapComponent> ent, ref MoveEvent args)
    {
        // A view rotation is handled in FrameUpdate.
        if (args.NewRotation == args.OldRotation || TerminatingOrDeleted(ent))
            return;

        UpdateProxy(ent, null, rebuild: false);
    }

    #region Proxy

    private void UpdateProxy(Entity<StrapComponent> ent, AppearanceComponent? appearance, bool rebuild)
    {
        if (appearance == null && !TryComp(ent, out appearance))
        {
            _occupied.Remove(ent);
            RemoveProxy(ent);
            return;
        }

        _appearance.TryGetData<bool>(ent, StrapVisuals.State, out var occupied, appearance);

        if (occupied)
            _occupied.Add(ent);
        else
            _occupied.Remove(ent);

        TryComp<StrapOverlayComponent>(ent, out var overlay);
        var armrests = occupied && overlay != null && overlay.Layers.Count > 0;
        var northCover = occupied && IsNorthCoverSeat(ent) && FacesNorth(ent);

        if (!armrests && !northCover)
        {
            RemoveProxy(ent);
            return;
        }

        if (!rebuild &&
            _proxies.TryGetValue(ent, out var existing) &&
            Exists(existing.Uid) &&
            existing.NorthCover == northCover)
        {
            return;
        }

        RemoveProxy(ent);

        if (!TryComp<SpriteComponent>(ent, out var strapSprite))
            return;

        var proxyUid = SpawnAttachedTo(overlay?.OverlayPrototype ?? DefaultProxyPrototype, ent.Owner.ToCoordinates());
        if (!TryComp<SpriteComponent>(proxyUid, out var proxySprite))
        {
            Del(proxyUid);
            return;
        }

        if (northCover)
        {
            _sprite.CopySprite((ent.Owner, strapSprite), (proxyUid, proxySprite));
        }
        else
        {
            // Tinted seats (sprite color set on the entity) must keep the same tint on their armrests.
            _sprite.SetColor((proxyUid, proxySprite), strapSprite.Color);
        }

        if (armrests)
        {
            foreach (var data in overlay!.Layers)
            {
                _sprite.AddLayer((proxyUid, proxySprite), data, null);
            }
        }

        var proxy = new Proxy(proxyUid, northCover);
        CollectArt(proxy, proxySprite);
        AddAnchorLayer((proxyUid, proxySprite));
        _sprite.SetDrawDepth((proxyUid, proxySprite), overlay?.OverlayDrawDepth ?? (int) DrawDepth.OverMobs);

        _proxies[ent] = proxy;
        UpdateSort(ent, proxy, proxySprite);
    }

    private void RemoveProxy(EntityUid strap)
    {
        if (!_proxies.Remove(strap, out var proxy))
            return;

        QueueDel(proxy.Uid);
    }

    // Vehicles handle their own layering.
    private bool IsNorthCoverSeat(EntityUid uid)
    {
        return !HasComp<VehicleComponent>(uid) && _tag.HasTag(uid, ChairTag);
    }

    private bool FacesNorth(EntityUid uid)
    {
        var angle = _transform.GetWorldRotation(uid) + _eye.CurrentEye.Rotation;
        return angle.GetCardinalDir() == Direction.North;
    }

    private static void CollectArt(Proxy proxy, SpriteComponent sprite)
    {
        var index = 0;
        foreach (var layer in sprite.AllLayers)
        {
            if (layer is SpriteComponent.Layer { Visible: true, ActualRsi: { } rsi } rsiLayer &&
                rsi.TryGetState(rsiLayer.State, out var state))
            {
                proxy.Art.Add(new ArtLayer(index, state, rsiLayer.Offset, MathF.Abs(rsiLayer.Scale.Y)));
            }

            index++;
        }
    }

    #endregion

    #region Sort

    // Sprite sorting uses the bottom of its bounds; a transparent layer can extend those bounds.
    private void AddAnchorLayer(Entity<SpriteComponent> proxy)
    {
        SpriteComponent.Layer? source = null;
        foreach (var layer in proxy.Comp.AllLayers)
        {
            if (layer is SpriteComponent.Layer { ActualRsi: not null } rsiLayer)
            {
                source = rsiLayer;
                break;
            }
        }

        if (source == null)
            return;

        var anchor = _sprite.AddBlankLayer(proxy);
        var anchorIndex = proxy.Comp.AllLayers.Count() - 1;
        _sprite.LayerSetRsi(anchor, source.ActualRsi, source.State);
        _sprite.LayerSetColor(anchor, Color.Transparent);
        _sprite.LayerSetVisible(anchor, false);
        _sprite.LayerMapSet((proxy.Owner, proxy.Comp), AnchorKey, anchorIndex);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        // A view rotation changes which seats face screen north. The art directions follow in UpdateSort.
        var eyeRotation = _eye.CurrentEye.Rotation;
        if (_lastEyeRotation != eyeRotation)
        {
            _lastEyeRotation = eyeRotation;

            _occupiedScratch.AddRange(_occupied);
            foreach (var strap in _occupiedScratch)
            {
                if (TryComp<StrapComponent>(strap, out var strapComp))
                    UpdateProxy((strap, strapComp), null, rebuild: false);
                else
                    _occupied.Remove(strap);
            }

            _occupiedScratch.Clear();
        }

        foreach (var (strap, proxy) in _proxies)
        {
            if (!TryComp<StrapComponent>(strap, out var strapComp) ||
                !TryComp<SpriteComponent>(proxy.Uid, out var proxySprite))
            {
                _toRemove.Add(strap);
                continue;
            }

            UpdateSort((strap, strapComp), proxy, proxySprite);
        }

        foreach (var strap in _toRemove)
        {
            RemoveProxy(strap);
            _occupied.Remove(strap);
        }

        _toRemove.Clear();
    }

    private void UpdateSort(Entity<StrapComponent> strap, Proxy proxy, SpriteComponent sprite)
    {
        var eyeRotation = _eye.CurrentEye.Rotation;
        var (proxyPosition, proxyRotation) = _transform.GetWorldPositionRotation(proxy.Uid);

        // The angle on the screen, as the sprite renderer uses it to select the RSI direction.
        var screenAngle = (proxyRotation + eyeRotation).Reduced();
        if (screenAngle.Theta < 0)
            screenAngle = new Angle(screenAngle.Theta + Math.Tau);

        int? depth = null;
        uint renderOrder = 0;
        var sitterBottom = float.MaxValue;

        foreach (var buckled in strap.Comp.BuckledEntities)
        {
            if (!TryComp<SpriteComponent>(buckled, out var sitterSprite) || !sitterSprite.Visible)
                continue;

            if (depth == null || sitterSprite.DrawDepth > depth)
            {
                depth = sitterSprite.DrawDepth;
                renderOrder = sitterSprite.RenderOrder;
            }

            var (position, rotation) = _transform.GetWorldPositionRotation(buckled);
            var bounds = _sprite.CalculateBounds((buckled, sitterSprite), position, rotation, eyeRotation);
            sitterBottom = MathF.Min(sitterBottom, ScreenBottom(bounds, eyeRotation));
        }

        var hasAnchor = _sprite.LayerMapTryGet((proxy.Uid, sprite), AnchorKey, out var anchorIndex, false);

        // No visible sitter, or a proxy that turns with the seat: draw the full art over all mobs.
        if (depth == null || !sprite.NoRotation || !hasAnchor)
        {
            var fallback = TryComp<StrapOverlayComponent>(strap, out var overlay)
                ? overlay.OverlayDrawDepth
                : (int) DrawDepth.OverMobs;

            if (sprite.DrawDepth != fallback)
                _sprite.SetDrawDepth((proxy.Uid, sprite), fallback);

            ApplyArt(proxy, sprite, screenAngle, float.NegativeInfinity);
            if (hasAnchor)
                SetLayerVisible(proxy.Uid, sprite, anchorIndex, false);

            return;
        }

        if (sprite.DrawDepth != depth.Value)
            _sprite.SetDrawDepth((proxy.Uid, sprite), depth.Value);

        // The sort compares the render order before the screen position.
        sprite.RenderOrder = renderOrder;

        // For a sprite that does not turn, local bounds are screen-aligned:
        // its screen bottom is the screen position of the entity plus the sprite offset plus the local bottom.
        var origin = eyeRotation.RotateVec(proxyPosition).Y + sprite.Offset.Y;
        var line = sitterBottom - SortEpsilon - origin;

        var ownBottom = ApplyArt(proxy, sprite, screenAngle, line);

        if (ownBottom <= line)
        {
            SetLayerVisible(proxy.Uid, sprite, anchorIndex, false);
            return;
        }

        var anchor = (SpriteComponent.Layer) sprite[anchorIndex];
        SetLayerVisible(proxy.Uid, sprite, anchorIndex, true);

        var height = _sprite.GetLocalBounds(anchor).Height;
        var offset = new Vector2(0f, line + height / 2f);
        if (Vector2.DistanceSquared(anchor.Offset, offset) > 1e-8f)
            _sprite.LayerSetOffset(anchor, offset);
    }

    // Cut art below the sort line so it cannot change the sort order.
    private float ApplyArt(Proxy proxy, SpriteComponent sprite, Angle screenAngle, float line)
    {
        var lowest = float.MaxValue;

        foreach (var art in proxy.Art)
        {
            var direction = SpriteComponent.Layer.GetDirection(art.State.RsiDirections, screenAngle);
            if (art.State.GetFrame(direction, 0) is not AtlasTexture frame)
                continue;

            var heightPx = (int) frame.SubRegion.Height;
            var tilesPerPixel = art.ScaleY / PixelsPerTile;
            var bottom = art.Offset.Y - heightPx * tilesPerPixel / 2f;

            var cut = float.IsNegativeInfinity(line) || line <= bottom
                ? 0
                : Math.Clamp((int) MathF.Floor((line - bottom) / tilesPerPixel), 0, heightPx);

            if (cut < heightPx)
                lowest = MathF.Min(lowest, bottom + cut * tilesPerPixel);

            if (art.Direction == direction && art.Cut == cut)
                continue;

            art.Direction = direction;
            art.Cut = cut;

            if (cut >= heightPx)
            {
                SetLayerVisible(proxy.Uid, sprite, art.Index, false);
                continue;
            }

            var region = frame.SubRegion;
            Texture texture = cut == 0
                ? frame
                : new AtlasTexture(frame.SourceTexture, new UIBox2(region.Left, region.Top, region.Right, region.Bottom - cut));

            _sprite.LayerSetTexture((proxy.Uid, sprite), art.Index, texture);
            _sprite.LayerSetOffset((proxy.Uid, sprite), art.Index, art.Offset + new Vector2(0f, cut * tilesPerPixel / 2f));
            SetLayerVisible(proxy.Uid, sprite, art.Index, true);
        }

        return lowest;
    }

    private void SetLayerVisible(EntityUid uid, SpriteComponent sprite, int index, bool visible)
    {
        if (sprite[index].Visible != visible)
            _sprite.LayerSetVisible((uid, sprite), index, visible);
    }

    private static float ScreenBottom(Box2Rotated bounds, Angle eyeRotation)
    {
        return MathF.Min(
            MathF.Min(eyeRotation.RotateVec(bounds.BottomLeft).Y, eyeRotation.RotateVec(bounds.BottomRight).Y),
            MathF.Min(eyeRotation.RotateVec(bounds.TopLeft).Y, eyeRotation.RotateVec(bounds.TopRight).Y));
    }

    #endregion
}
