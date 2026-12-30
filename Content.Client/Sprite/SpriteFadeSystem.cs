// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Client.Gameplay;
using Content.Shared.Sprite;
using Robust.Client.GameObjects;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.State;
using Robust.Client.UserInterface.CustomControls;
using Robust.Client.UserInterface;
using Robust.Shared.Map;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Physics;
using Robust.Shared.Timing;

namespace Content.Client.Sprite;

public sealed class SpriteFadeSystem : EntitySystem
{
    /*
     * If the player entity is obstructed under the specified components then it will drop the alpha for that entity
     * so the player is still visible.
     */

    [Dependency] private readonly IPlayerManager _playerManager = default!;
    [Dependency] private readonly IStateManager _stateManager = default!;
    [Dependency] private readonly FixtureSystem _fixtures = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly IUserInterfaceManager _uiManager = default!;
    [Dependency] private readonly IInputManager _inputManager = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly SpriteSystem _sprite = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private readonly List<(MapCoordinates Point, bool ExcludeBoundingBox)> _points = new();
    private readonly List<EntityUid> _cachedFadeTargets = new();
    private readonly HashSet<EntityUid> _cachedFadeTargetSet = new();

    private readonly HashSet<FadingSpriteComponent> _comps = new();

    private EntityQuery<SpriteComponent> _spriteQuery;
    private EntityQuery<SpriteFadeComponent> _fadeQuery;
    private EntityQuery<FadingSpriteComponent> _fadingQuery;
    private EntityQuery<FixturesComponent> _fixturesQuery;
    private EntityQuery<TransformComponent> _xformQuery;
    private GameTick _cachedTick;
    private EntityUid? _cachedPlayer;
    private ScreenCoordinates _cachedMousePos;
    private MapCoordinates _cachedHoveredMapPos;
    private MapCoordinates _cachedPlayerMapPos;
    private State? _cachedState;
    private IViewportControl? _lastHoverViewport;
    private bool _fadeCacheInitialized;

    private const float TargetAlpha = 0.4f;
    private const float ChangeRate = 1f;

    public override void Initialize()
    {
        base.Initialize();

        _spriteQuery = GetEntityQuery<SpriteComponent>();
        _fadeQuery = GetEntityQuery<SpriteFadeComponent>();
        _fadingQuery = GetEntityQuery<FadingSpriteComponent>();
        _fixturesQuery = GetEntityQuery<FixturesComponent>();
        _xformQuery = GetEntityQuery<TransformComponent>();

        SubscribeLocalEvent<FadingSpriteComponent, ComponentShutdown>(OnFadingShutdown);
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _cachedFadeTargets.Clear();
        _cachedFadeTargetSet.Clear();
        _points.Clear();
        _comps.Clear();
        _lastHoverViewport = null;
        _cachedState = null;
        _fadeCacheInitialized = false;
    }

    private void OnFadingShutdown(EntityUid uid, FadingSpriteComponent component, ref ComponentShutdown args)
    {
        if (MetaData(uid).EntityLifeStage >= EntityLifeStage.Terminating || !TryComp<SpriteComponent>(uid, out var sprite))
            return;

        _sprite.SetColor((uid, sprite), sprite.Color.WithAlpha(component.OriginalAlpha));
    }

    /// <summary>
    ///     Adds sprites to the fade set, and brings their alpha downwards
    /// </summary>
    private void FadeIn(float change)
    {
        var player = _playerManager.LocalEntity;
        var hovered = _uiManager.CurrentlyHovered as IViewportControl;
        var mouseScreen = _inputManager.MouseScreenPosition;
        TransformComponent? playerXform = null;
        var playerMapPos = MapCoordinates.Nullspace;

        if (player is { } playerUid && _xformQuery.TryComp(playerUid, out var xform))
        {
            playerXform = xform;
            playerMapPos = _transform.GetMapCoordinates(playerUid, xform: xform);
        }

        var state = _stateManager.CurrentState as GameplayState;
        var playerSprite = player is { } spriteOwner && _spriteQuery.TryGetComponent(spriteOwner, out var localSprite) ? localSprite : null;
        var hasHoveredPoint = hovered != null && mouseScreen.IsValid;
        var hoveredMapPos = hasHoveredPoint ? hovered!.PixelToMap(mouseScreen.Position) : MapCoordinates.Nullspace;

        if (!_fadeCacheInitialized ||
            _cachedTick != _timing.CurTick ||
            _cachedPlayer != player ||
            !ReferenceEquals(_lastHoverViewport, hovered) ||
            !_cachedMousePos.Equals(mouseScreen) ||
            !_cachedHoveredMapPos.Equals(hoveredMapPos) ||
            !_cachedPlayerMapPos.Equals(playerMapPos) ||
            !ReferenceEquals(_cachedState, state))
        {
            _fadeCacheInitialized = true;
            _cachedTick = _timing.CurTick;
            _cachedPlayer = player;
            _lastHoverViewport = hovered;
            _cachedMousePos = mouseScreen;
            _cachedHoveredMapPos = hoveredMapPos;
            _cachedPlayerMapPos = playerMapPos;
            _cachedState = state;
            RebuildFadeTargets(player, hasHoveredPoint, hoveredMapPos, playerMapPos, playerXform, state, playerSprite);
        }

        if (player is not { } local || !_spriteQuery.TryGetComponent(local, out var currentPlayerSprite))
            return;

        foreach (var ent in _cachedFadeTargets)
        {
            if (ent == local ||
                !_fadeQuery.HasComponent(ent) ||
                !_spriteQuery.TryGetComponent(ent, out var sprite) ||
                sprite.DrawDepth < currentPlayerSprite.DrawDepth)
            {
                continue;
            }

            if (!_fadingQuery.TryComp(ent, out var fading))
            {
                fading = AddComp<FadingSpriteComponent>(ent);
                fading.OriginalAlpha = sprite.Color.A;
            }

            _comps.Add(fading);
            var newColor = Math.Max(sprite.Color.A - change, TargetAlpha);

            if (!sprite.Color.A.Equals(newColor))
            {
                _sprite.SetColor((ent, sprite), sprite.Color.WithAlpha(newColor));
            }
        }
    }

    private void RebuildFadeTargets(
        EntityUid? player,
        bool hasHoveredPoint,
        MapCoordinates hoveredMapPos,
        MapCoordinates playerMapPos,
        TransformComponent? playerXform,
        GameplayState? state,
        SpriteComponent? playerSprite)
    {
        _cachedFadeTargets.Clear();
        _cachedFadeTargetSet.Clear();
        _points.Clear();

        // ExcludeBoundingBox is set if we don't want to fade this sprite within the collision bounding boxes for the given POI
        if (hasHoveredPoint)
            _points.Add((hoveredMapPos, true));

        if (player is { } playerUid && playerXform != null)
            _points.Add((playerMapPos, false));

        if (state == null || playerSprite == null || player == null)
            return;

        foreach (var (mapPos, excludeBB) in _points)
        {
            // Also want to handle large entities even if they may not be clickable.
            foreach (var ent in state.GetClickableEntities(mapPos, excludeFaded: false))
            {
                if (ent == player ||
                    !_fadeQuery.HasComponent(ent) ||
                    !_spriteQuery.TryGetComponent(ent, out var sprite) ||
                    sprite.DrawDepth < playerSprite.DrawDepth)
                {
                    continue;
                }

                // If it intersects a fixture ignore it.
                if (excludeBB && _fixturesQuery.TryComp(ent, out var body))
                {
                    var transform = _physics.GetPhysicsTransform(ent);
                    var collided = false;

                    foreach (var fixture in body.Fixtures.Values)
                    {
                        if (!fixture.Hard)
                            continue;

                        if (_fixtures.TestPoint(fixture.Shape, transform, mapPos.Position))
                        {
                            collided = true;
                            break;
                        }
                    }

                    // Check next entity
                    if (collided)
                        continue;
                }

                if (_cachedFadeTargetSet.Add(ent))
                    _cachedFadeTargets.Add(ent);
            }
        }
    }

    /// <summary>
    ///     Bring sprites back up to their original alpha if they aren't in the fade set, and removes their fade component when done
    /// </summary>
    private void FadeOut(float change)
    {
        if (Count<FadingSpriteComponent>() == 0)
            return;

        var query = AllEntityQuery<FadingSpriteComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (_comps.Contains(comp))
                continue;

            if (!_spriteQuery.TryGetComponent(uid, out var sprite))
                continue;

            var newColor = Math.Min(sprite.Color.A + change, comp.OriginalAlpha);

            if (!newColor.Equals(sprite.Color.A))
            {
                _sprite.SetColor((uid, sprite), sprite.Color.WithAlpha(newColor));
            }
            else
            {
                RemCompDeferred<FadingSpriteComponent>(uid);
            }
        }
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var change = ChangeRate * frameTime;

        FadeIn(change);
        FadeOut(change);

        _comps.Clear();
    }
}