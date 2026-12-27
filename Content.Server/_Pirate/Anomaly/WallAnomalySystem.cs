// SPDX-License-Identifier: AGPL-3.0-or-later
// Adapted from Impstation's WallAnomalySystem (c2fcd2beb948).

using Content.Server.Destructible;
using Content.Shared.Anomaly;
using Content.Shared.Anomaly.Components;
using Content.Shared.Maps;
using Robust.Shared.Map.Components;

namespace Content.Server._Pirate.Anomaly;

public sealed class WallAnomalySystem : EntitySystem
{
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly TurfSystem _turf = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WallSpawnAnomalyComponent, AnomalyPulseEvent>(OnPulse);
        SubscribeLocalEvent<WallSpawnAnomalyComponent, AnomalySupercriticalEvent>(OnSupercritical);
        SubscribeLocalEvent<WallSpawnAnomalyComponent, AnomalyStabilityChangedEvent>(OnStabilityChanged);
        SubscribeLocalEvent<WallSpawnAnomalyComponent, AnomalySeverityChangedEvent>(OnSeverityChanged);
        SubscribeLocalEvent<WallSpawnAnomalyComponent, AnomalyShutdownEvent>(OnShutdown);
    }

    private void OnPulse(Entity<WallSpawnAnomalyComponent> ent, ref AnomalyPulseEvent args)
    {
        ConvertWalls(ent, s => s.SpawnOnPulse, args.Severity * args.Stability * args.PowerModifier);
    }

    private void OnSupercritical(Entity<WallSpawnAnomalyComponent> ent, ref AnomalySupercriticalEvent args)
    {
        ConvertWalls(ent, s => s.SpawnOnSuperCritical, args.PowerModifier);
    }

    private void OnStabilityChanged(Entity<WallSpawnAnomalyComponent> ent, ref AnomalyStabilityChangedEvent args)
    {
        ConvertWalls(ent, s => s.SpawnOnStabilityChanged, args.Severity * args.Stability);
    }

    private void OnSeverityChanged(Entity<WallSpawnAnomalyComponent> ent, ref AnomalySeverityChangedEvent args)
    {
        ConvertWalls(ent, s => s.SpawnOnSeverityChanged, args.Severity * args.Stability);
    }

    private void OnShutdown(Entity<WallSpawnAnomalyComponent> ent, ref AnomalyShutdownEvent args)
    {
        if (!args.Supercritical)
            ConvertWalls(ent, s => s.SpawnOnShutdown, 1);
    }

    private void ConvertWalls(Entity<WallSpawnAnomalyComponent> ent, Func<AnomalySpawnSettings, bool> active, float power)
    {
        var xform = Transform(ent);
        if (xform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return;

        foreach (var entry in ent.Comp.Entries)
        {
            var settings = entry.Settings;
            if (!active(settings))
                continue;

            var remaining = (int) (MathHelper.Lerp(settings.MinAmount, settings.MaxAmount, power) + 0.5f);
            var area = new Circle(_transform.GetWorldPosition(xform), settings.MaxRange);
            foreach (var tile in _map.GetTilesIntersecting(gridUid, grid, area))
            {
                if (remaining <= 0)
                    break;

                // Pirate: the broad Wall tag also covers reinforced walls. Skip those and mounted equipment.
                var anchored = _map.GetAnchoredEntities(gridUid, grid, tile.GridIndices);
                if (!anchored.MoveNext())
                    continue;

                var wall = anchored.Current;
                if (anchored.MoveNext() || Prototype(wall)?.ID != "WallSolid" || !HasComp<DestructibleComponent>(wall) ||
                    EntityManager.IsQueuedForDeletion(wall) || !IsInterior(grid, tile.GridIndices))
                    continue;

                Spawn(entry.Wall, Transform(wall).Coordinates);
                QueueDel(wall);
                remaining--;
            }
        }
    }

    private bool IsInterior(MapGridComponent grid, Vector2i center)
    {
        // Protect the outer hull and the edges of breaches, including corners.
        for (var x = -1; x <= 1; x++)
        {
            for (var y = -1; y <= 1; y++)
            {
                if (!_map.TryGetTile(grid, center + new Vector2i(x, y), out var tile) || tile.IsEmpty || _turf.IsSpace(tile))
                    return false;
            }
        }

        return true;
    }
}
