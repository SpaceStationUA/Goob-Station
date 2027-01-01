// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Concurrent;
using System.Numerics;
using Content.Goobstation.Common.CCVar;
using Content.Shared.GameTicking;
using Content.Shared.Ghost;
using Content.Shared.Movement.Components;
using Content.Shared.StationAi;
using Content.Shared.Silicons.StationAi;
using Content.Shared._Pirate.AudioMuffle;
using Content.Shared._Pirate.CCVars;
using Robust.Client.Audio;
using Robust.Client.GameObjects;
using Robust.Client.Physics;
using Robust.Client.Player;
using Robust.Shared;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client._Pirate.AudioMuffle;

public sealed partial class AudioMuffleSystem : SharedAudioMuffleSystem
{
    [Dependency] private readonly SharedTransformSystem _xform = default!;
    [Dependency] private readonly Robust.Client.Physics.PhysicsSystem _physics = default!;
    [Dependency] private readonly AudioSystem _audio = default!;
    [Dependency] private readonly MapSystem _map = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;

    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly SharedMapSystem _mapManager = default!;
    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private EntityQuery<GhostComponent> _ghostQuery;
    private EntityQuery<SpectralComponent> _spectralQuery;
    private EntityQuery<RelayInputMoverComponent> _relayedQuery;
    private EntityQuery<AiEyeComponent> _aiEyeQuery;
    private EntityQuery<SoundBlockerComponent> _blockerQuery;

    // Tile indices -> blocker entities
    [ViewVariables]
    public readonly Dictionary<Vector2i, HashSet<Entity<SoundBlockerComponent>>> ReverseBlockerIndicesDict = new();

    // Tile indices -> data
    [ViewVariables]
    public Dictionary<Vector2i, MuffleTileData> TileDataDict { get; private set; } = new();

    [ViewVariables]
    public Entity<MapGridComponent>? PlayerGrid;

    [ViewVariables]
    public Vector2i? OldPlayerTile;

    private const int AudioRange = (int) SharedAudioSystem.DefaultSoundRange;

    private EntityUid? _frameAiListener;
    private bool _pathfindingEnabled = true;
    private float _maxRayLength;

    // Pirate: Robust accepts a single occlusion override. Combine ringing with the
    // existing per-source smoothing, AI listener and door-aware paths.
    public float ExtraOcclusion { get; set; }

    private const float OcclusionSmoothingTau = 0.12f;
    private const float OcclusionStaleSeconds = 2f;
    private readonly ConcurrentDictionary<EntityUid, (float Value, TimeSpan LastSeen)> _smoothedOcclusion = new();
    private readonly List<EntityUid> _occlusionPruneBuf = new();
    private float _occlusionPruneAccum;

    public override void Initialize()
    {
        base.Initialize();

        _ghostQuery = GetEntityQuery<GhostComponent>();
        _spectralQuery = GetEntityQuery<SpectralComponent>();
        _relayedQuery = GetEntityQuery<RelayInputMoverComponent>();
        _aiEyeQuery = GetEntityQuery<AiEyeComponent>();
        _blockerQuery = GetEntityQuery<SoundBlockerComponent>();

        _xform.OnGlobalMoveEvent += OnMove;

        UpdatesOutsidePrediction = true;
        UpdatesBefore.Add(typeof(AudioSystem));

        SubscribeLocalEvent<LocalPlayerDetachedEvent>(OnLocalPlayerDetached);
        SubscribeLocalEvent<LocalPlayerAttachedEvent>(OnLocalPlayerAttached);

        SubscribeLocalEvent<SoundBlockerComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<SoundBlockerComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<SoundBlockerComponent, AfterAutoHandleStateEvent>(OnBlockerState);

        SubscribeNetworkEvent<RoundRestartCleanupEvent>(OnRestart);

        _audio.GetOcclusionOverride += OnOcclusion;

        Subs.CVar(_cfg, PirateVars.AudioMufflePathfinding, OnPathfindingChanged, true);
        Subs.CVar(_cfg, GoobCVars.SoundPropagation, OnPathfindingChanged, true);
        Subs.CVar(_cfg, CVars.AudioRaycastLength, value => _maxRayLength = value, true);
    }

    private void OnPathfindingChanged(bool _)
    {
        var enabled = _cfg.GetCVar(PirateVars.AudioMufflePathfinding) && _cfg.GetCVar(GoobCVars.SoundPropagation);
        if (_pathfindingEnabled == enabled)
            return;

        _pathfindingEnabled = enabled;
        ClearDicts();
        if (enabled && ResolvePlayer() is { } player)
            PlayerMoved(player, _xform.GetMapCoordinates(player));
    }

    public override void Shutdown()
    {
        base.Shutdown();

        ClearDicts();
        _smoothedOcclusion.Clear();

        _xform.OnGlobalMoveEvent -= OnMove;

        _audio.GetOcclusionOverride -= OnOcclusion;
    }

    private void OnRestart(RoundRestartCleanupEvent ev)
    {
        ClearDicts();
        _smoothedOcclusion.Clear();
    }

    private void ResetAllBlockers(EntityUid player)
    {
        if (!_pathfindingEnabled)
            return;

        var query = EntityQueryEnumerator<SoundBlockerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var blocker, out var xform))
        {
            ResetBlockerMuffle(player, (uid, xform, blocker));
        }
    }

    private void OnBlockerState(Entity<SoundBlockerComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        if (ResolvePlayer() is not { } player)
            return;

        ResetBlockerMuffle(player, (ent, null, ent));
    }

    private void OnStartup(Entity<SoundBlockerComponent> ent, ref ComponentStartup args)
    {
        if (ResolvePlayer() is not { } player)
            return;

        ResetBlockerMuffle(player, (ent, null, ent));
    }

    private void OnShutdown(Entity<SoundBlockerComponent> ent, ref ComponentShutdown args)
    {
        RemoveBlocker(ent);
    }

    private void OnLocalPlayerAttached(LocalPlayerAttachedEvent ev)
    {
        ClearDicts();
        if (_pathfindingEnabled && ResolvePlayer() is { } player)
            PlayerMoved(player, _xform.GetMapCoordinates(player));
    }

    private void OnLocalPlayerDetached(LocalPlayerDetachedEvent ev)
    {
        ClearDicts();
        _smoothedOcclusion.Clear();
    }

    private void OnMove(ref MoveEvent ev)
    {
        if (!_pathfindingEnabled || ev.OldPosition == ev.NewPosition || _player.LocalEntity is not { } local)
            return;

        var uid = ev.Entity.Owner;
        if (HasComp<MapGridComponent>(uid))
            return;

        // ResolvePlayer can do a spatial camera query for AI. Filter unrelated moves first.
        _relayedQuery.TryComp(local, out var relay);
        var isRelayed = uid == relay?.RelayEntity;
        var isBlocker = _blockerQuery.HasComp(uid);
        var isCamera = relay != null && _aiEyeQuery.HasComp(relay.RelayEntity) && HasComp<StationAiVisionComponent>(uid);
        if (uid != local && !isBlocker && !isRelayed && !isCamera)
            return;

        if (ResolvePlayer() is not { } player)
            return;

        // Moving the nearest camera away can switch the listener even if the AI eye stays put.
        if (isCamera && uid != player)
            PlayerMoved(player, _xform.GetMapCoordinates(player));

        if (uid != player && !isBlocker && !isRelayed)
            return;

        var newMap = ev.NewPosition.IsValid(EntityManager)
            ? _xform.ToMapCoordinates(ev.NewPosition)
            : MapCoordinates.Nullspace;

        ProcessEntityMove(player, uid, newMap);

        var childEnumerator = ev.Entity.Comp1.ChildEnumerator;
        while (childEnumerator.MoveNext(out var child))
        {
            ProcessEntityMove(player, child, newMap);
        }
    }

    private void ProcessEntityMove(EntityUid player,
        EntityUid uid,
        MapCoordinates newPosition)
    {
        // ResolvePlayer returns "fake" player (ai vision entity) if local entity is ai eye
        if (_relayedQuery.TryComp(_player.LocalEntity, out var relay) &&
            uid == relay.RelayEntity && player != relay.RelayEntity)
        {
            PlayerMoved(player, _xform.GetMapCoordinates(player));
            return;
        }

        if (uid == player)
        {
            PlayerMoved(player, newPosition);
            return;
        }

        if (_blockerQuery.TryComp(uid, out var blocker))
        {
            ResetBlockerMuffle(player, (uid, null, blocker), newPosition);
        }
    }

    private void ClearDicts()
    {
        _frameAiListener = null;
        PlayerGrid = null;
        OldPlayerTile = null;
        TileDataDict.Clear();
        _pathsDirty = false;
        _previousTiles.Clear();
        _frontier.Clear();

        // The same tile indices can occur on another grid. Invalidate both sides together.
        foreach (var blockers in ReverseBlockerIndicesDict.Values)
        {
            foreach (var blocker in blockers)
                blocker.Comp.Indices = null;
        }
        ReverseBlockerIndicesDict.Clear();
    }

    public EntityUid? ResolvePlayer()
    {
        if (_player.LocalEntity is not { } player)
            return null;

        if (_relayedQuery.TryComp(player, out var relay) && _aiEyeQuery.HasComp(relay.RelayEntity))
        {
            if (FindNearestAiVisionEntity(relay.RelayEntity) is { } entity)
                return entity;

            return relay.RelayEntity;
        }

        if (_ghostQuery.HasComp(player) || _spectralQuery.HasComp(player))
            return null;

        return player;
    }

    public EntityUid? FindNearestAiVisionEntity(EntityUid player)
    {
        var includeSyndicateCameras = _player.LocalEntity is { } viewer &&
                                      TryComp<StationAiOverlayComponent>(viewer, out var overlay) &&
                                      overlay.IncludeSyndicateCameras;
        var coords = _xform.GetMapCoordinates(player);
        var nearest = _lookup.GetEntitiesInRange<StationAiVisionComponent>(coords, AudioRange);
        EntityUid? result = null;
        var distance = float.MaxValue;
        foreach (var (uid, vision) in nearest)
        {
            if (!vision.Enabled ||
                !includeSyndicateCameras && HasComp<Content.Shared._Pirate.SurveillanceCamera.SyndicateOnlyVisionComponent>(uid))
                continue;

            var dist = (coords.Position - _xform.GetMapCoordinates(uid).Position).Length();

            if (result != null && dist >= distance)
                continue;

            result = uid;
            distance = dist;
        }

        return result;
    }

    public Entity<MapGridComponent>? ResolvePlayerGrid(MapCoordinates pos)
    {
        if (Exists(PlayerGrid) && !PlayerGrid.Value.Comp.Deleted &&
            _xform.GetMapId(PlayerGrid.Value.Owner) == pos.MapId)
            return PlayerGrid.Value;

        // Parallel audio jobs can read the current graph, but only movement may replace it.
        return null;
    }

    private void RemoveBlocker(Entity<SoundBlockerComponent> blocker)
    {
        if (blocker.Comp.Indices is { } blockerIndices)
            AddOrRemoveBlocker(blocker, blockerIndices, false);
    }

    internal void PlayerMoved(EntityUid player, MapCoordinates newPos)
    {
        if (!_pathfindingEnabled || newPos == MapCoordinates.Nullspace)
            return;

        if (!_mapManager.TryFindGridAt(newPos, out var grid, out var gridComp))
        {
            // EVA uses raycasts. Drop the old grid once, without scanning every blocker in space.
            if (PlayerGrid != null || OldPlayerTile != null || ReverseBlockerIndicesDict.Count != 0)
                ClearDicts();
            return;
        }

        var tile = _map.TileIndicesFor((grid, gridComp), newPos);
        if (PlayerGrid?.Owner != grid || OldPlayerTile is not { } previous)
        {
            ClearDicts();
            PlayerGrid = (grid, gridComp);
            ResetAllBlockers(player);
            OldPlayerTile = tile;
            Expand(tile);
            return;
        }

        // AI eye motion can resolve to the same camera for many consecutive frames.
        if (previous == tile)
            return;

        OldPlayerTile = tile;
        Expand(tile);
    }

    internal void ResetBlockerMuffle(EntityUid player,
        Entity<TransformComponent?, SoundBlockerComponent?> blocker,
        MapCoordinates? newPosition = null)
    {
        if (!_pathfindingEnabled)
            return;

        if (!Resolve(blocker, ref blocker.Comp1, ref blocker.Comp2, false))
            return;

        Entity<SoundBlockerComponent> blockerEnt = (blocker.Owner, blocker.Comp2);

        var playerXform = Transform(player);
        var blockerXform = blocker.Comp1;

        // Detaching from PVS moves a blocker to nullspace without shutting it down.
        var blockerPos = newPosition ?? _xform.GetMapCoordinates(blocker.Owner, blockerXform);
        if (blockerPos == MapCoordinates.Nullspace)
        {
            RemoveBlocker(blockerEnt);
            return;
        }

        var pos = _xform.GetMapCoordinates(player, playerXform);

        var oldIndices = blockerEnt.Comp.Indices;

        if (pos == MapCoordinates.Nullspace)
        {
            if (!Exists(PlayerGrid) || PlayerGrid.Value.Comp.Deleted ||
                _xform.GetMapId(PlayerGrid.Value.Owner) != blockerPos.MapId)
                return;

            ResetBlockerOnGrid(PlayerGrid.Value, blockerEnt, blockerPos, oldIndices);
            return;
        }

        if (pos.MapId != blockerPos.MapId)
        {
            if (blockerEnt.Comp.Indices is { } indices)
                oldIndices = indices;

            if (oldIndices == null)
                return;

            AddOrRemoveBlocker(blockerEnt, oldIndices.Value, false);
            return;
        }

        if (TryFindCommonPlayerGrid(pos, blockerPos) is { } grid)
            ResetBlockerOnGrid(grid, blockerEnt, blockerPos, oldIndices);
        else if (oldIndices != null)
            AddOrRemoveBlocker(blockerEnt, oldIndices.Value, false);
    }

    private void ResetBlockerOnGrid(Entity<MapGridComponent> grid,
        Entity<SoundBlockerComponent> blocker,
        MapCoordinates blockerPos,
        Vector2i? oldIndices)
    {
        var indices = _map.TileIndicesFor(grid, blockerPos);
        if (oldIndices != null)
        {
            if (indices == oldIndices.Value)
            {
                InvalidatePathsAt(indices);
                return;
            }

            AddOrRemoveBlocker(blocker, oldIndices.Value, false);
        }

        AddOrRemoveBlocker(blocker, indices, true);
    }

    public Entity<MapGridComponent>? TryFindCommonPlayerGrid(MapCoordinates pos, MapCoordinates other)
    {
        if (ResolvePlayerGrid(pos) is { } grid &&
            _mapManager.TryFindGridAt(other, out var gridB, out _) && grid.Owner == gridB)
            return grid;

        return null;
    }

    public float GetTotalTileCost(Vector2i tile)
    {
        if (!ReverseBlockerIndicesDict.TryGetValue(tile, out var blockers))
            return 0f;

        var total = 0f;
        foreach (var blocker in blockers)
        {
            if (!Exists(blocker))
                continue;

            total += GetBlockerCost(blocker.Comp);
        }

        return total;
    }

    public static float GetBlockerCost(SoundBlockerComponent blocker)
    {
        if (!blocker.Active)
            return 0f;

        var percent = MathF.Max(blocker.SoundBlockPercent, 0f);
        return percent > 0.99f ? 400f : -(1f / (percent - 1f)) * 4f - 4f;
    }

    private float OnOcclusion(MapCoordinates listener, Vector2 delta, float distance, EntityUid? ignoredEnt)
        => GetOcclusion(listener, delta, distance, ignoredEnt) + ExtraOcclusion;

    private float GetOcclusion(MapCoordinates listener, Vector2 delta, float distance, EntityUid? ignoredEnt)
    {
        // Parallel streams share the camera picked on the main thread for this frame.
        var camera = _frameAiListener is { } ai && Exists(ai) ? _frameAiListener : null;
        if (distance < 0.1f || (camera ?? ResolvePlayer()) is not { } player)
            return SmoothOcclusion(ignoredEnt, 0f);

        // ResolvePlayer returns nearest entity that provides ai vision, if it cannot find any, it returns ai eye
        // itself, which means no cameras nearby => all audio is muffled
        if (distance > AudioRange || _aiEyeQuery.HasComp(player))
            return SmoothOcclusion(ignoredEnt, 100f);

        if (!_pathfindingEnabled)
            return SmoothOcclusion(ignoredEnt, CalculateRaycastOcclusion(listener, delta, distance, ignoredEnt));

        var xform = Transform(player);
        var playerPos = _xform.GetMapCoordinates(player, xform);
        if (playerPos.MapId != listener.MapId)
            return SmoothOcclusion(ignoredEnt, CalculateRaycastOcclusion(listener, delta, distance, ignoredEnt));

        var audioPos = new MapCoordinates(listener.Position + delta, listener.MapId);
        // Both the ray origin and its direction must use the resolved listener (e.g. an AI camera).
        delta = audioPos.Position - playerPos.Position;
        distance = delta.Length();

        if (TryFindCommonPlayerGrid(playerPos, audioPos) is not { } grid ||
            xform.GridUid is { } listenerGrid && listenerGrid != grid.Owner)
            return SmoothOcclusion(ignoredEnt, CalculateRaycastOcclusion(playerPos, delta, distance, ignoredEnt));

        var root = _map.TileIndicesFor(grid, playerPos);
        var tile = _map.TileIndicesFor(grid, audioPos);
        var target = OldPlayerTile != root || !TileDataDict.TryGetValue(tile, out var data)
            ? CalculateRaycastOcclusion(playerPos, delta, distance, ignoredEnt)
            : CalculatePathfindingOcclusion(root, tile, data);

        return SmoothOcclusion(ignoredEnt, target);
    }

    internal float SmoothOcclusion(EntityUid? source, float target)
    {
        // Robust passes the audio parent. Unrelated static sounds share a grid or map parent.
        if (source is not { } src || HasComp<MapGridComponent>(src) || HasComp<MapComponent>(src))
            return target;

        var now = _timing.RealTime;

        if (!_smoothedOcclusion.TryGetValue(src, out var prev))
        {
            _smoothedOcclusion[src] = (target, now);
            return target;
        }

        var dt = (float)(now - prev.LastSeen).TotalSeconds;
        if (dt <= 0f)
        {
            _smoothedOcclusion[src] = (prev.Value, now);
            return prev.Value;
        }

        // Clamp big gaps (paused client, alt-tab) so we don't take a giant single step.
        if (dt > 0.25f)
            dt = 0.25f;

        var alpha = 1f - MathF.Exp(-dt / OcclusionSmoothingTau);
        var smoothed = prev.Value + (target - prev.Value) * alpha;
        _smoothedOcclusion[src] = (smoothed, now);
        return smoothed;
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        // Cameras may lose power or be cut while both the camera and the AI eye stand still.
        _frameAiListener = null;
        if (_relayedQuery.TryComp(_player.LocalEntity, out var relay) && _aiEyeQuery.HasComp(relay.RelayEntity))
        {
            var listener = FindNearestAiVisionEntity(relay.RelayEntity) ?? relay.RelayEntity;
            if (_pathfindingEnabled)
                PlayerMoved(listener, _xform.GetMapCoordinates(listener));

            _frameAiListener = listener;
        }

        RefreshPaths();

        _occlusionPruneAccum += frameTime;
        if (_occlusionPruneAccum < 1f || _smoothedOcclusion.Count == 0)
            return;
        _occlusionPruneAccum = 0f;

        var threshold = _timing.RealTime - TimeSpan.FromSeconds(OcclusionStaleSeconds);
        _occlusionPruneBuf.Clear();
        foreach (var (key, (_, lastSeen)) in _smoothedOcclusion)
        {
            if (lastSeen < threshold)
                _occlusionPruneBuf.Add(key);
        }
        foreach (var key in _occlusionPruneBuf)
            _smoothedOcclusion.TryRemove(key, out _);
        _occlusionPruneBuf.Clear();
    }

    private float CalculatePathfindingOcclusion(Vector2i playerIndices,
        Vector2i pos,
        MuffleTileData tileData)
    {
        // Use Euclidean distance to match AudioRange and CalculateRaycastOcclusion, which
        // also work in Euclidean tile units. Manhattan over-counted on diagonals.
        var playerDist = Vector2.Distance(pos, playerIndices);
        var muffleLevel = tileData.TotalCost + (playerDist - AudioRange) / 4f - GetTotalTileCost(pos);
        return CalculateOcclusion(muffleLevel);
    }

    private float CalculateRaycastOcclusion(MapCoordinates listener,
        Vector2 delta,
        float distance,
        EntityUid? ignoredEnt)
    {
        var rayLength = MathF.Min(distance, _maxRayLength);
        if (delta == Vector2.Zero || distance == 0f)
            return 0f; // you are inside the source?

        var dir = (delta / distance).Normalized();
        var ray = new CollisionRay(listener.Position, dir, _audio.OcclusionCollisionMask);

        var results = _physics.IntersectRayWithPredicate(listener.MapId,
            ray,
            rayLength,
            x => x == ignoredEnt || !_blockerQuery.HasComp(x),
            false);

        var muffleLevel = 0f;
        foreach (var result in results)
        {
            muffleLevel += GetBlockerCost(_blockerQuery.Comp(result.HitEntity));
        }

        return CalculateOcclusion(muffleLevel + distance);
    }

    private static float CalculateOcclusion(float muffleLevel)
    {
        return MathF.Pow(muffleLevel / 8f, 4f);
    }
}
