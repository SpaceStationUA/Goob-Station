// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.GameTicking;
using Content.Server.Spawners.Components;
using Content.Server.Station.Systems;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server.Spawners.EntitySystems;

public sealed class SpawnPointSystem : EntitySystem
{
    [Dependency] private readonly GameTicker _gameTicker = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly StationSystem _stationSystem = default!;
    [Dependency] private readonly StationSpawningSystem _stationSpawning = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<PlayerSpawningEvent>(OnPlayerSpawning);
    }

    private void OnPlayerSpawning(PlayerSpawningEvent args)
    {
        if (args.SpawnResult != null)
            return;

        // TODO: Cache all this if it ends up important.
        var points = EntityQueryEnumerator<SpawnPointComponent, TransformComponent>();
        // Pirate: keep fallback points on the requested station, even with other maps loaded.
        var lateJoinPositions = new List<EntityCoordinates>();
        var jobPositions = new List<EntityCoordinates>();
        var passengerPositions = new List<EntityCoordinates>();

        while (points.MoveNext(out var uid, out var spawnPoint, out var xform))
        {
            if (args.Station != null && _stationSystem.GetOwningStation(uid, xform) != args.Station)
                continue;

            if (spawnPoint.SpawnType == SpawnPointType.LateJoin)
            {
                lateJoinPositions.Add(xform.Coordinates);
                continue;
            }

            if (spawnPoint.SpawnType != SpawnPointType.Job)
                continue;

            if (args.Job == null || spawnPoint.Job == null || spawnPoint.Job == args.Job)
                jobPositions.Add(xform.Coordinates);
            else if (spawnPoint.Job == GameTicker.FallbackOverflowJob)
                passengerPositions.Add(xform.Coordinates);
        }

        var lateJoin = _gameTicker.RunLevel == GameRunLevel.InRound;
        var possiblePositions = lateJoin ? lateJoinPositions : jobPositions;
        if (possiblePositions.Count == 0)
            possiblePositions = lateJoin ? jobPositions : lateJoinPositions;
        if (possiblePositions.Count == 0)
            possiblePositions = passengerPositions;

        if (possiblePositions.Count == 0)
        {
            Log.Warning($"No suitable spawn points on {ToPrettyString(args.Station)} for job {args.Job} at {_gameTicker.RunLevel}.");
            return;
        }

        var spawnLoc = _random.Pick(possiblePositions);

        args.SpawnResult = _stationSpawning.SpawnPlayerMob(
            spawnLoc,
            args.Job,
            args.HumanoidCharacterProfile,
            args.Station,
            ckey: args.Ckey); // Pirate ckey for restricted players
    }
}
