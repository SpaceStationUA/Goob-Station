// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Fluids.EntitySystems; // Pirate
using Content.Server.Shuttles.Components;
using Content.Shared.Atmos;
using Content.Shared.Fluids.Components; // Pirate
using Content.Shared.Maps;
using Content.Shared.Spreader;
using Content.Shared.Tag;
using Robust.Shared.Collections;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.Server.Spreader;

/// <summary>
/// Handles generic spreading logic, where one anchored entity spreads to neighboring tiles.
/// </summary>
public sealed class SpreaderSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _prototype = default!;
    [Dependency] private readonly IRobustRandom _robustRandom = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly TagSystem _tag = default!;
    [Dependency] private readonly TurfSystem _turf = default!;
    [Dependency] private readonly PuddleSystem _puddles = default!; // Pirate

    /// <summary>
    /// Assigns each spreader prototype a dense index into the per-grid budget arrays.
    /// </summary>
    private readonly Dictionary<string, int> _prototypeIndex = new();

    /// <summary>
    /// Cached maximum number of updates per spreader prototype, indexed by <see cref="_prototypeIndex"/>.
    /// </summary>
    private int[] _prototypeMaxUpdates = [];

    /// <summary>
    /// Remaining number of updates per grid & prototype.
    /// </summary>
    private readonly Dictionary<EntityUid, int[]> _gridUpdates = [];

    private readonly List<EntityUid> _dueGrids = new();
    private readonly List<(EntityUid Uid, ActiveEdgeSpreaderComponent Comp)> _spreaderBuffer = new();

    private EntityQuery<EdgeSpreaderComponent> _query;
    private EntityQuery<TransformComponent> _xformQuery;
    private EntityQuery<AirtightComponent> _airtightQuery;
    private EntityQuery<DockingComponent> _dockQuery;

    // goob edit - faster smoke.
    // it's funny how it's stored here and spreader prototype updates have 0 references.
    public const float SpreadCooldownSeconds = .33f;

    private static readonly ProtoId<TagPrototype> IgnoredTag = "SpreaderIgnore";

    /// <inheritdoc/>
    public override void Initialize()
    {
        SubscribeLocalEvent<AirtightChanged>(OnAirtightChanged);
        SubscribeLocalEvent<GridInitializeEvent>(OnGridInit);
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypeReload);

        SubscribeLocalEvent<EdgeSpreaderComponent, EntityTerminatingEvent>(OnTerminating);
        SetupPrototypes();

        _query = GetEntityQuery<EdgeSpreaderComponent>();
        _xformQuery = GetEntityQuery<TransformComponent>();
        _airtightQuery = GetEntityQuery<AirtightComponent>();
        _dockQuery = GetEntityQuery<DockingComponent>();
    }

    private void OnPrototypeReload(PrototypesReloadedEventArgs obj)
    {
        if (obj.WasModified<EdgeSpreaderPrototype>())
            SetupPrototypes();
    }

    private void SetupPrototypes()
    {
        _prototypeIndex.Clear();
        var maxUpdates = new List<int>();
        foreach (var proto in _prototype.EnumeratePrototypes<EdgeSpreaderPrototype>())
        {
            _prototypeIndex[proto.ID] = maxUpdates.Count;
            maxUpdates.Add(proto.UpdatesPerSecond);
        }

        _prototypeMaxUpdates = maxUpdates.ToArray();
    }

    private void OnAirtightChanged(ref AirtightChanged ev)
    {
        ActivateSpreadableNeighbors(ev.Entity, ev.Position);
    }

    private void OnGridInit(GridInitializeEvent ev)
    {
        EnsureComp<SpreaderGridComponent>(ev.EntityUid);
    }

    private void OnTerminating(Entity<EdgeSpreaderComponent> entity, ref EntityTerminatingEvent args)
    {
        ActivateSpreadableNeighbors(entity);
    }

    /// <inheritdoc/>
    public override void Update(float frameTime)
    {
        // Advance grid accumulators even with no active spreaders. This keeps idle ticks
        // allocation-free while preserving the accumulator timing when spreading resumes.
        if (Count<ActiveEdgeSpreaderComponent>() == 0)
        {
            var idleGrids = EntityQueryEnumerator<SpreaderGridComponent>();
            while (idleGrids.MoveNext(out _, out var grid))
            {
                grid.UpdateAccumulator -= frameTime;
                if (grid.UpdateAccumulator <= 0)
                    grid.UpdateAccumulator += SpreadCooldownSeconds;
            }

            return;
        }

        // Check which grids are valid for spreading
        var spreadGrids = EntityQueryEnumerator<SpreaderGridComponent>();
        _dueGrids.Clear();

        while (spreadGrids.MoveNext(out var uid, out var grid))
        {
            grid.UpdateAccumulator -= frameTime;
            if (grid.UpdateAccumulator > 0)
                continue;

            grid.UpdateAccumulator += SpreadCooldownSeconds;

            if (!_gridUpdates.TryGetValue(uid, out var budgets) ||
                budgets.Length != _prototypeMaxUpdates.Length)
            {
                budgets = new int[_prototypeMaxUpdates.Length];
                _gridUpdates[uid] = budgets;
            }

            Array.Copy(_prototypeMaxUpdates, budgets, _prototypeMaxUpdates.Length);
            _dueGrids.Add(uid);
        }

        if (_dueGrids.Count == 0)
            return;

        var query = EntityQueryEnumerator<ActiveEdgeSpreaderComponent>();
        _spreaderBuffer.Clear();

        // Build a list of all existing Edgespreaders, shuffle them
        while (query.MoveNext(out var uid, out var comp))
        {
            _spreaderBuffer.Add((uid, comp));
        }

        _robustRandom.Shuffle(_spreaderBuffer);

        // Remove the EdgeSpreaderComponent from any entity
        // that doesn't meet a few trivial prerequisites
        foreach (var (uid, comp) in _spreaderBuffer)
        {
            // Get xform first, as entity may have been deleted due to interactions triggered by other spreaders.
            if (!_xformQuery.TryGetComponent(uid, out var xform))
                continue;

            if (xform.GridUid == null)
            {
                RemComp(uid, comp);
                continue;
            }

            if (!_gridUpdates.TryGetValue(xform.GridUid.Value, out var groupUpdates))
                continue;

            if (!_query.TryGetComponent(uid, out var spreader))
            {
                RemComp(uid, comp);
                continue;
            }

            if (!_prototypeIndex.TryGetValue(spreader.Id, out var prototypeIndex))
                continue;

            var updates = groupUpdates[prototypeIndex];
            if (updates < 1)
                continue;

            // Edge detection logic is to be handled
            // by the subscribing system, see KudzuSystem
            // for a simple example
            Spread(uid, xform, spreader.Id, ref updates);
            groupUpdates[prototypeIndex] = updates;
        }
    }

    private void Spread(EntityUid uid, TransformComponent xform, ProtoId<EdgeSpreaderPrototype> prototype, ref int updates)
    {
        GetNeighbors(uid, xform, prototype, out var freeTiles, out _, out var neighbors, out var allNeighbors); // Pirate

        var ev = new SpreadNeighborsEvent()
        {
            NeighborFreeTiles = freeTiles,
            Neighbors = neighbors,
            AllNeighbors = allNeighbors, // Pirate
            Updates = updates,
        };

        RaiseLocalEvent(uid, ref ev);
        updates = ev.Updates;
    }

    /// <summary>
    /// Gets the neighboring node data for the specified entity and the specified node group.
    /// </summary>
    public void GetNeighbors(EntityUid uid, TransformComponent comp, ProtoId<EdgeSpreaderPrototype> prototype, out ValueList<(MapGridComponent, TileRef)> freeTiles, out ValueList<Vector2i> occupiedTiles, out ValueList<EntityUid> neighbors)
    {
        GetNeighborsCore(uid, comp, prototype, out freeTiles, out occupiedTiles, out neighbors, out _, trackOccupied: true);
    }

    // Pirate: expose geometric neighbors only for spreaders that can cross airtight tiles and space.
    private void GetNeighbors(EntityUid uid, TransformComponent comp, ProtoId<EdgeSpreaderPrototype> prototype,
        out ValueList<(MapGridComponent, TileRef)> freeTiles, out ValueList<Vector2i> occupiedTiles,
        out ValueList<EntityUid> neighbors, out ValueList<(EntityUid, MapGridComponent, Vector2i)> allNeighbors)
    {
        GetNeighborsCore(uid, comp, prototype, out freeTiles, out occupiedTiles, out neighbors, out allNeighbors, trackOccupied: false);
    }

    private void GetNeighborsCore(EntityUid uid, TransformComponent comp, ProtoId<EdgeSpreaderPrototype> prototype,
        out ValueList<(MapGridComponent, TileRef)> freeTiles, out ValueList<Vector2i> occupiedTiles,
        out ValueList<EntityUid> neighbors, out ValueList<(EntityUid, MapGridComponent, Vector2i)> allNeighbors,
        bool trackOccupied)
    {
        allNeighbors = [];
        freeTiles = [];
        occupiedTiles = [];
        neighbors = [];
        if (!_prototype.Resolve(prototype, out var spreaderPrototype))
            return;

        if (!TryComp<MapGridComponent>(comp.GridUid, out var grid))
            return;

        var tile = _map.TileIndicesFor(comp.GridUid.Value, grid, comp.Coordinates);
        var spreaderQuery = _query;
        var airtightQuery = _airtightQuery;
        var dockQuery = _dockQuery;
        var xformQuery = _xformQuery;
        var blockedAtmosDirs = AtmosDirection.Invalid;

        // Due to docking ports they may not necessarily be opposite directions.
        var neighborTiles = new ValueList<(EntityUid entity, MapGridComponent grid, Vector2i Indices, AtmosDirection OtherDir, AtmosDirection OurDir)>();

        // Check if anything on our own tile blocking that direction.
        var ourEnts = _map.GetAnchoredEntities(comp.GridUid.Value, grid, tile);

        while (ourEnts.MoveNext(out var ent))
        {
            // Spread via docks in a special-case.
            if (dockQuery.TryGetComponent(ent, out var dock) &&
                dock.Docked &&
                xformQuery.TryGetComponent(ent, out var xform) &&
                xformQuery.TryGetComponent(dock.DockedWith, out var dockedXform) &&
                TryComp<MapGridComponent>(dockedXform.GridUid, out var dockedGrid))
            {
                neighborTiles.Add((dockedXform.GridUid.Value, dockedGrid, _map.CoordinatesToTile(dockedXform.GridUid.Value, dockedGrid, dockedXform.Coordinates), xform.LocalRotation.ToAtmosDirection(), dockedXform.LocalRotation.ToAtmosDirection()));
            }

            // Goobstation
            if (spreaderPrototype.IgnoreBlockedTiles)
                continue;

            // If we're on a blocked tile work out which directions we can go.
            if (!airtightQuery.TryGetComponent(ent, out var airtight) || !airtight.AirBlocked ||
                _tag.HasTag(ent.Value, IgnoredTag))
            {
                continue;
            }

            foreach (var value in new[] { AtmosDirection.North, AtmosDirection.East, AtmosDirection.South, AtmosDirection.West })
            {
                if ((value & airtight.AirBlockedDirection) == 0x0)
                    continue;

                blockedAtmosDirs |= value;
                break;
            }
            break;
        }

        // Add the normal neighbors.
        for (var i = 0; i < 4; i++)
        {
            var atmosDir = (AtmosDirection) (1 << i);
            var neighborPos = tile.Offset(atmosDir);
            neighborTiles.Add((comp.GridUid.Value, grid, neighborPos, atmosDir, i.ToOppositeDir()));
        }

        foreach (var (neighborEnt, neighborGrid, neighborPos, ourAtmosDir, otherAtmosDir) in neighborTiles)
        {
            if (spreaderPrototype.IgnoreBlockedTiles && !spreaderPrototype.PreventSpreadOnSpaced) // Pirate
                allNeighbors.Add((neighborEnt, neighborGrid, neighborPos));

            // This tile is blocked to that direction.
            if ((blockedAtmosDirs & ourAtmosDir) != 0x0)
                continue;

            if (!_map.TryGetTileRef(neighborEnt, neighborGrid, neighborPos, out var tileRef) || tileRef.Tile.IsEmpty)
                continue;

            if (spreaderPrototype.PreventSpreadOnSpaced && _turf.IsSpace(tileRef))
                continue;

            var directionEnumerator = _map.GetAnchoredEntities(neighborEnt, neighborGrid, neighborPos);

            // Goob edit start
            if (!spreaderPrototype.IgnoreBlockedTiles)
            {
                var occupied = false;

                while (directionEnumerator.MoveNext(out var ent))
                {
                    if (!airtightQuery.TryGetComponent(ent, out var airtight) || !airtight.AirBlocked || _tag.HasTag(ent.Value, IgnoredTag))
                    {
                        continue;
                    }

                    if ((airtight.AirBlockedDirection & otherAtmosDir) == 0x0)
                        continue;

                    occupied = true;
                    break;
                }

                if (occupied)
                    continue;

                directionEnumerator = _map.GetAnchoredEntities(neighborEnt, neighborGrid, neighborPos);
            }

            // Goob edit end

            var foundSpreader = false;
            while (directionEnumerator.MoveNext(out var ent))
            {
                if (!spreaderQuery.TryGetComponent(ent, out var spreader))
                    continue;

                if (spreader.Id != prototype)
                    continue;

                neighbors.Add(ent.Value);
                if (trackOccupied)
                    occupiedTiles.Add(neighborPos);
                foundSpreader = true;
                break;
            }

            if (!foundSpreader)
                freeTiles.Add((neighborGrid, tileRef));
        }
    }

    /// <summary>
    /// This function activates all spreaders that are adjacent to a given entity. This also activates other spreaders
    /// on the same tile as the current entity (for thin airtight entities like windoors).
    /// </summary>
    public void ActivateSpreadableNeighbors(EntityUid origin, (EntityUid Grid, Vector2i Tile)? position = null)
    {
        Vector2i tile;
        EntityUid gridUid;
        MapGridComponent? gridComp;

        if (position == null)
        {
            var transform = Transform(origin);
            if (!TryComp(transform.GridUid, out gridComp) || TerminatingOrDeleted(transform.GridUid.Value))
                return;

            tile = _map.TileIndicesFor(transform.GridUid.Value, gridComp, transform.Coordinates);
            gridUid = transform.GridUid.Value;
        }
        else
        {
            if (!TryComp(position.Value.Grid, out gridComp))
                return;
            (gridUid, tile) = position.Value;
        }

        var anchored = _map.GetAnchoredEntities(gridUid, gridComp, tile);
        while (anchored.MoveNext(out var entity))
        {
            // Don't re-activate the terminating entity
            if (entity == origin)
                continue;
            DebugTools.Assert(Transform(entity.Value).Anchored);

            // Activate any edge spreaders that are non-terminating
            ActivateNeighbor(entity.Value);
        }

        for (var i = 0; i < Atmospherics.Directions; i++)
        {
            var direction = (AtmosDirection) (1 << i);
            var adjacentTile = SharedMapSystem.GetDirection(tile, direction.ToDirection());
            anchored = _map.GetAnchoredEntities(gridUid, gridComp, adjacentTile);

            while (anchored.MoveNext(out var entity))
            {
                DebugTools.Assert(Transform(entity.Value).Anchored);

                // Activate any edge spreaders that are non-terminating
                ActivateNeighbor(entity.Value);
            }
        }
    }

    private void ActivateNeighbor(EntityUid uid)
    {
        if (!_query.HasComp(uid) || TerminatingOrDeleted(uid))
            return;

        // Pirate: an opened door or a deleted neighbor cannot spread a shallow puddle.
        if (TryComp<PuddleComponent>(uid, out var puddle) && _puddles.CurrentVolume(uid, puddle) <= puddle.OverflowVolume)
            return;

        EnsureComp<ActiveEdgeSpreaderComponent>(uid);
    }

    public bool RequiresFloorToSpread(EntProtoId<EdgeSpreaderComponent> spreader)
    {
        if (!_prototype.Index(spreader).TryGetComponent<EdgeSpreaderComponent>(out var spreaderComp, EntityManager.ComponentFactory))
            return false;

        return _prototype.Index(spreaderComp.Id).PreventSpreadOnSpaced;
    }
}
