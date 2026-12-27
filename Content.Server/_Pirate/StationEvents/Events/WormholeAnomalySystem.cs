// SPDX-License-Identifier: AGPL-3.0-only
// WWhiteDreamProject/wwdpublic #156, 3c59bc496e. Keep the drift and jump ranges,
// but sample only habitable tiles on the same station floor.

using Content.Server.Atmos.EntitySystems;
using Content.Shared.Atmos;
using Content.Shared.Chasm;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Content.Shared.Teleportation.Components;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.StationEvents.Events;

[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class WormholeAnomalyComponent : Component
{
    [DataField] public TimeSpan PulseInterval = TimeSpan.FromSeconds(15);
    [DataField] public float MaxShuffleRadius = 12f;
    [DataField] public SoundSpecifier TeleportSound = new SoundPathSpecifier("/Audio/Effects/teleport_arrival.ogg");
    [AutoPausedField] public TimeSpan NextPulse;
}

public sealed class WormholeAnomalySystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly AtmosphereSystem _atmosphere = default!;
    [Dependency] private readonly TurfSystem _turf = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WormholeAnomalyComponent, MapInitEvent>(OnInit);
    }

    private void OnInit(Entity<WormholeAnomalyComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.NextPulse = _timing.CurTime + ent.Comp.PulseInterval;
        var xform = Transform(ent);
        if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var mapGrid) ||
            !IsSafeTile((grid, mapGrid), _map.CoordinatesToTile(grid, mapGrid, xform.Coordinates), ent.Owner) &&
            !Move(ent.Owner, xform, ent.Comp.MaxShuffleRadius))
            QueueDel(ent);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<WormholeAnomalyComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var anomaly, out var xform))
        {
            if (_timing.CurTime < anomaly.NextPulse)
                continue;

            anomaly.NextPulse = _timing.CurTime + anomaly.PulseInterval;
            if (Move(uid, xform, anomaly.MaxShuffleRadius))
                _audio.PlayPvs(anomaly.TeleportSound, uid);
        }
    }

    private bool Move(EntityUid uid, TransformComponent xform, float radius)
    {
        return FindDestination(xform, radius) is { } target &&
               _transform.AnchorEntity((uid, xform, MetaData(uid)), target);
    }

    // A failed search should leave the traveller in place, never use an unchecked final roll.
    public EntityCoordinates? FindDestination(TransformComponent xform, float radius)
    {
        if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var mapGrid))
            return null;

        var origin = xform.Coordinates;
        var start = _map.CoordinatesToTile(grid, mapGrid, origin);
        for (var i = 0; i < 20; i++)
        {
            var candidate = origin.Offset(_random.NextVector2(radius));
            var tile = _map.CoordinatesToTile(grid, mapGrid, candidate);
            if (tile == start || !IsSafeTile((grid, mapGrid), tile))
                continue;

            return _map.GridTileToLocal(grid, mapGrid, tile);
        }

        return null;
    }

    public bool IsSafeDestination(EntityCoordinates coords)
    {
        return _transform.GetGrid(coords) is { } grid && TryComp<MapGridComponent>(grid, out var mapGrid) &&
               IsSafeTile((grid, mapGrid), _map.CoordinatesToTile(grid, mapGrid, coords));
    }

    private bool IsSafeTile(Entity<MapGridComponent> grid, Vector2i tile, EntityUid? except = null)
    {
        if (Transform(grid).MapUid is not { } map ||
            !_map.TryGetTile(grid.Comp, tile, out var floor) || floor.IsEmpty || _turf.IsSpace(floor) ||
            _atmosphere.IsTileSpace(grid.Owner, map, tile) || _atmosphere.IsTileAirBlockedCached(grid.Owner, tile) ||
            _atmosphere.IsHotspotActive(grid.Owner, tile))
            return false;

        var air = _atmosphere.GetTileMixture(grid.Owner, map, tile);
        if (air == null || !_atmosphere.IsMixtureProbablySafe(air))
            return false;

        // IsMixtureProbablySafe checks only temperature and total pressure. Require breathable
        // oxygen (18 kPa) and less than 0.2% combined contaminants.
        var oxygen = air.GetMoles(Gas.Oxygen);
        var total = air.TotalMoles;
        if (oxygen * air.Pressure < 18f * total || oxygen + air.GetMoles(Gas.Nitrogen) <= 0.998f * total)
            return false;

        foreach (var anchored in _map.GetAnchoredEntities(grid.Owner, grid.Comp, tile))
        {
            if (anchored != except && (HasComp<PortalComponent>(anchored) || HasComp<ChasmComponent>(anchored)))
                return false;
        }

        return !_turf.IsTileBlocked(grid.Owner, tile, CollisionGroup.MobMask, grid.Comp);
    }
}
