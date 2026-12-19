// SPDX-License-Identifier: MIT
// Ported from ss14Starlight/space-station-14 fbb8161b.
using System.Numerics;
using Content.Server.Beam;
using Content.Server.Mining;
using Content.Server.Station.Systems;
using Content.Server._Pirate.StationGoals;
using Content.Server._Pirate.Cargo;
using Content.Shared._Pirate.MeteorShield;
using Content.Shared.GameTicking;
using Content.Shared.Interaction;
using Content.Shared.Physics;
using Content.Shared.Station.Components;
using Content.Shared.Storage.Components;
using Robust.Server.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.MeteorShield;

public sealed partial class MeteorShieldSystem : SharedMeteorShieldSystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly BeamSystem _beam = default!;
    [Dependency] private readonly MapSystem _map = default!;
    [Dependency] private readonly StationSystem _station = default!;
    [Dependency] private readonly StationGoalSystem _goals = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;

    public const string CoverageKey = "MeteorShieldCoverage";

    private const int CoverageSamples = 72;
    private const float ApproachOffset = 2f;

    private static readonly TimeSpan _coverageInterval = TimeSpan.FromSeconds(5);

    private TimeSpan _nextCoverage;
    private int _nextDesignation = 1;
    private readonly Dictionary<EntityUid, (float Coverage, byte Exposed)> _coverage = [];
    private readonly Dictionary<MapId, int> _destroyed = [];
    private readonly List<(EntityUid Uid, MapCoordinates Coords, float Range)> _activeSatellites = [];

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
        SubscribeLocalEvent<ContainerManagerComponent, CargoDeliveryEvent>(OnDelivery);
        SubscribeLocalEvent<MeteorShieldSatelliteComponent, MapInitEvent>(OnSatelliteMapInit);
        Subs.BuiEvents<MeteorShieldConsoleComponent>(MeteorShieldConsoleUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnConsoleOpened);
            subs.Event<MeteorShieldToggleMessage>(OnConsoleToggle);
        });
    }

    private void OnRoundRestart(RoundRestartCleanupEvent ev)
    {
        _nextDesignation = 1;
        _nextCoverage = TimeSpan.Zero;
        _coverage.Clear();
        _destroyed.Clear();
    }

    // Pirate: two stations may share a map, but their remote controls are independent.
    private void OnDelivery(Entity<ContainerManagerComponent> crate, ref CargoDeliveryEvent args)
    {
        if (!TryComp<EntityStorageComponent>(crate, out var storage))
            return;

        foreach (var item in storage.Contents.ContainedEntities)
        {
            if (TryComp<MeteorShieldSatelliteComponent>(item, out var satellite))
                satellite.PurchasedBy = args.Station;
        }
    }

    private void OnSatelliteMapInit(Entity<MeteorShieldSatelliteComponent> ent, ref MapInitEvent _)
    {
        ent.Comp.Designation = _nextDesignation++;
        Dirty(ent);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        _activeSatellites.Clear();

        var query = EntityQueryEnumerator<MeteorShieldSatelliteComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var satellite, out var xform))
        {
            if (!satellite.Active)
                continue;

            if (!IsInSpace(uid))
            {
                SetActive((uid, satellite), false);
                continue;
            }

            var coords = _transform.GetMapCoordinates(uid, xform);
            _activeSatellites.Add((uid, coords, satellite.Range));

            if (now < satellite.NextCheck)
                continue;

            satellite.NextCheck = now + satellite.CheckInterval;
            ShootMeteors((uid, satellite), coords);
        }

        if (now >= _nextCoverage)
        {
            _nextCoverage = now + _coverageInterval;
            UpdateCoverage();
        }
    }

    private void ShootMeteors(Entity<MeteorShieldSatelliteComponent> satellite, MapCoordinates coords)
    {
        foreach (var meteor in _lookup.GetEntitiesInRange<MeteorComponent>(coords, satellite.Comp.Range))
        {
            if (TerminatingOrDeleted(meteor) || EntityManager.IsQueuedForDeletion(meteor)
                || !_interaction.InRangeUnobstructed(satellite.Owner, meteor.Owner, satellite.Comp.Range, CollisionGroup.Impassable))
                continue;

            _beam.TryCreateBeam(satellite, meteor, satellite.Comp.BeamPrototype);
            QueueDel(meteor);
            _destroyed[coords.MapId] = _destroyed.GetValueOrDefault(coords.MapId) + 1;
        }
    }

    private void UpdateCoverage()
    {
        var stations = EntityQueryEnumerator<StationDataComponent>();
        while (stations.MoveNext(out var station, out var data))
        {
            var coverage = ComputeCoverage((station, data));
            _coverage[station] = coverage;
            _goals.ReportProgress(station, CoverageKey, MathF.Floor(coverage.Coverage * 100f));
        }

        var consoles = EntityQueryEnumerator<MeteorShieldConsoleComponent>();
        while (consoles.MoveNext(out var uid, out var console))
            UpdateConsole((uid, console));
    }

    private (float Coverage, byte Exposed) ComputeCoverage(Entity<StationDataComponent> station)
    {
        if (_station.GetLargestGrid((station, station.Comp)) is not { } gridUid
            || !TryComp<MapGridComponent>(gridUid, out var grid))
            return (0f, 0);

        var mapId = Transform(gridUid).MapID;
        var satellites = _activeSatellites.FindAll(s => s.Coords.MapId == mapId);
        if (satellites.Count == 0)
            return (0f, byte.MaxValue);

        var bounds = _transform.GetWorldMatrix(gridUid).TransformBox(grid.LocalAABB);
        var center = bounds.Center;
        var radius = (bounds.Size.Length() / 2f) + 4f;

        byte exposed = 0;
        var sampled = 0;
        var covered = 0;
        for (var i = 0; i < CoverageSamples; i++)
        {
            var direction = new Angle(Math.Tau * i / CoverageSamples).ToVec();
            if (!TryFindHull(gridUid, grid, center, direction, radius, out var hullDistance))
                continue;

            sampled++;
            var approach = new MapCoordinates(center + (direction * (hullDistance + ApproachOffset)), mapId);
            var protectedApproach = false;
            foreach (var (satellite, coords, range) in satellites)
            {
                if ((coords.Position - approach.Position).Length() > range
                    || !_interaction.InRangeUnobstructed(coords, approach, range, CollisionGroup.Impassable, uid => uid == satellite))
                    continue;

                protectedApproach = true;
                covered++;
                break;
            }

            if (!protectedApproach)
                exposed |= (byte) (1 << (((i + 4) / 9) % 8));
        }

        return (sampled == 0 ? 0f : (float) covered / sampled, exposed);
    }

    private bool TryFindHull(EntityUid gridUid, MapGridComponent grid, Vector2 center, Vector2 direction, float radius, out float distance)
    {
        for (distance = radius; distance > 0f; distance -= 0.5f)
        {
            if (_map.TryGetTileRef(gridUid, grid, center + (direction * distance), out var tile) && !tile.Tile.IsEmpty)
                return true;
        }

        return false;
    }

    #region Console

    private void OnConsoleOpened(Entity<MeteorShieldConsoleComponent> ent, ref BoundUIOpenedEvent args)
        => UpdateConsole(ent);

    // All decks control the same perimeter that contributes to the station goal.
    private MapId PerimeterMap(EntityUid console)
    {
        if (_station.GetOwningStation(console) is { } station &&
            _station.GetLargestGrid(station) is { } grid)
            return Transform(grid).MapID;

        return Transform(console).MapID;
    }

    private void OnConsoleToggle(Entity<MeteorShieldConsoleComponent> ent, ref MeteorShieldToggleMessage args)
    {
        if (!_ui.IsUiOpen(ent.Owner, MeteorShieldConsoleUiKey.Key, args.Actor)
            || !TryGetEntity(args.Satellite, out var uid)
            || !TryComp<MeteorShieldSatelliteComponent>(uid, out var satellite)
            || satellite.PurchasedBy != _station.GetOwningStation(ent)
            || Transform(uid.Value).MapID != PerimeterMap(ent))
            return;

        TryToggle((uid.Value, satellite), args.Actor);
        UpdateConsole(ent);
    }

    private void UpdateConsole(Entity<MeteorShieldConsoleComponent> ent)
    {
        if (!_ui.IsUiOpen(ent.Owner, MeteorShieldConsoleUiKey.Key))
            return;

        var consoleMap = PerimeterMap(ent);
        var state = new MeteorShieldConsoleUiState
        {
            Destroyed = _destroyed.GetValueOrDefault(consoleMap),
        };

        var center = _transform.GetWorldPosition(ent);
        var owner = _station.GetOwningStation(ent);
        if (owner is { } station)
        {
            (state.Coverage, state.Exposed) = _coverage.GetValueOrDefault(station);
            if (_goals.TryGetActiveTarget(station, CoverageKey, out var target))
                state.GoalCoverage = target / 100f;

            if (_station.GetLargestGrid(station) is { } grid && TryComp<MapGridComponent>(grid, out var gridComp))
                center = _transform.GetWorldMatrix(grid).TransformBox(gridComp.LocalAABB).Center;
        }

        var query = EntityQueryEnumerator<MeteorShieldSatelliteComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var satellite, out var xform))
        {
            if (xform.MapID != consoleMap || satellite.PurchasedBy != owner)
                continue;

            state.Satellites.Add(new MeteorShieldSatelliteState
            {
                Entity = GetNetEntity(uid),
                Designation = Designation(satellite),
                Active = satellite.Active,
                InSpace = IsInSpace(uid),
                Distance = (_transform.GetWorldPosition(xform) - center).Length(),
            });
        }

        state.Satellites.Sort((a, b) => a.Designation.Length != b.Designation.Length
            ? a.Designation.Length.CompareTo(b.Designation.Length)
            : string.Compare(a.Designation, b.Designation, StringComparison.Ordinal));
        _ui.SetUiState(ent.Owner, MeteorShieldConsoleUiKey.Key, state);
    }

    #endregion
}
