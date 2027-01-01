using Content.Goobstation.Shared.Audio;
using Content.Shared.Buckle.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Content.Shared.Movement.Components;
using Content.Shared.Storage.Components;
using Content.Shared.Tag;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;
using Robust.Shared.Prototypes;

namespace Content.Goobstation.Client.Audio.Propagation;

public sealed partial class RoomEchoSystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedRoofSystem _roof = default!;
    [Dependency] private TagSystem _tag = default!;
    [Dependency] private EntityQuery<AcousticMaterialComponent> _materialQuery = default!;
    [Dependency] private EntityQuery<DoorComponent> _doorQuery = default!;
    [Dependency] private EntityQuery<EntityStorageComponent> _storageQuery = default!;
    [Dependency] private EntityQuery<FootstepModifierComponent> _footstepQuery = default!;
    [Dependency] private EntityQuery<OccluderComponent> _occluderQuery = default!;
    [Dependency] private EntityQuery<RoofComponent> _roofQuery = default!;
    [Dependency] private EntityQuery<StrapComponent> _strapQuery = default!;

    private static readonly ProtoId<TagPrototype> WindowTag = "Window";
    private static readonly ProtoId<TagPrototype> DirectionalWindowTag = "DirectionalWindow";
    private static readonly ProtoId<SoundCollectionPrototype> CarpetFootsteps = "FootstepCarpet";

    private const int Radius = 20;
    private const int Size = Radius * 2 + 1;

    private const float FurnitureAbsorption = 0.5f;
    private const float CarpetAbsorption = 0.6f;
    private static readonly TimeSpan RebuildInterval = TimeSpan.FromSeconds(0.25);

    // Pirate: AudioMuffleSystem already computes the cheapest paths to sound sources.
    // Echo only needs the connected room, stopping at each doorway, even an open one.
    private static readonly Vector2i[] Neighbors = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];
    private readonly Vector2i[] _queue = new Vector2i[Size * Size];
    private readonly bool[] _scanned = new bool[Size * Size];
    private readonly bool[] _inRoom = new bool[Size * Size];
    private TimeSpan _nextRebuild;
    private EntityUid? _grid;
    private Vector2i _origin;
    private AcousticRoom _room;

    private AcousticRoom GetRoom()
    {
        var listener = _audio.GetListenerCoordinates();
        if (listener.MapId == MapId.Nullspace || !_map.TryFindGridAt(listener, out var gridUid, out var grid))
        {
            _grid = null;
            return default;
        }

        var origin = _map.TileIndicesFor(gridUid, grid, listener);
        if (_grid == gridUid && _origin == origin && _timing.RealTime < _nextRebuild)
            return _room;

        _grid = gridUid;
        _origin = origin;
        _nextRebuild = _timing.RealTime + RebuildInterval;
        _room = MeasureRoom((gridUid, grid));
        return _room;
    }

    private static int ToIndex(Vector2i offset) => (offset.Y + Radius) * Size + offset.X + Radius;

    private AcousticRoom MeasureRoom(Entity<MapGridComponent> grid)
    {
        Array.Clear(_scanned);
        Array.Clear(_inRoom);
        _queue[0] = Vector2i.Zero;
        _inRoom[ToIndex(Vector2i.Zero)] = _scanned[ToIndex(Vector2i.Zero)] = true;
        var area = 1;
        var edges = 0;
        var exposed = 0;
        var hasRoof = _roofQuery.TryComp(grid, out var roof);
        Scan(grid, _origin, out var absorption);

        for (var i = 0; i < area; i++)
        {
            var offset = _queue[i];
            var tile = _origin + offset;
            if (!_map.TryGetTileRef(grid, grid.Comp, tile, out var tileRef)
                || tileRef.Tile.IsEmpty
                || hasRoof && !_roof.IsRooved((grid.Owner, grid.Comp, roof!), tile))
                exposed++;

            foreach (var direction in Neighbors)
            {
                var next = offset + direction;
                if (Math.Abs(next.X) > Radius || Math.Abs(next.Y) > Radius)
                {
                    edges++;
                    continue;
                }

                var index = ToIndex(next);
                if (!_scanned[index])
                {
                    _scanned[index] = true;
                    if (Scan(grid, _origin + next, out var dampening))
                    {
                        _inRoom[index] = true;
                        _queue[area++] = next;
                        absorption += dampening;
                    }
                }

                if (!_inRoom[index])
                    edges++;
            }
        }

        return new AcousticRoom(
            area,
            edges * edges / (16f * area),
            absorption / area,
            (float) exposed / area);
    }

    private bool Scan(Entity<MapGridComponent> grid, Vector2i tile, out float absorption)
    {
        absorption = 0f;
        var anchored = _map.GetAnchoredEntities(grid, tile);
        while (anchored.MoveNext(out var anchoredUid))
        {
            var uid = anchoredUid.Value;
            if (_doorQuery.HasComp(uid))
                return false;

            if (_materialQuery.TryComp(uid, out var material))
            {
                if (material.Muffling > 0f)
                    return false;

                absorption = MathF.Max(absorption, material.Absorption);
                continue;
            }

            if (_occluderQuery.TryComp(uid, out var occluder) && occluder.Enabled
                || _tag.HasTag(uid, DirectionalWindowTag) || _tag.HasTag(uid, WindowTag))
                return false;

            absorption = MathF.Max(absorption, GetAbsorption(uid));
        }

        return true;
    }

    private float GetAbsorption(EntityUid uid)
    {
        if (_footstepQuery.TryComp(uid, out var footstep)
            && footstep.FootstepSoundCollection is SoundCollectionSpecifier collection
            && collection.Collection == CarpetFootsteps)
            return CarpetAbsorption;

        return _strapQuery.HasComp(uid) || _storageQuery.HasComp(uid) ? FurnitureAbsorption : 0f;
    }
}
