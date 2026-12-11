// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.GameTicking;
using Content.Server.Spawners.Components;
using Content.Server.Station.Systems;
using Robust.Shared.Prototypes;

namespace Content.Server._Pirate.Kitchen;

public sealed class KitchenPetSystem : EntitySystem
{
    [Dependency] private readonly StationSystem _stations = default!;

    private static readonly EntProtoId Pet = "MobKoboldYipYap";

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<GameRunLevelChangedEvent>(OnRunLevelChanged);
    }

    private void OnRunLevelChanged(GameRunLevelChangedEvent args)
    {
        if (args.New != GameRunLevel.InRound)
            return;

        // Keep existing maps playable without placing a marker at every chef spawn.
        var kitchens = new Dictionary<EntityUid, EntityUid>();
        var spawns = EntityQueryEnumerator<SpawnPointComponent>();
        while (spawns.MoveNext(out var uid, out var point))
        {
            if (point.Job?.Id == "Chef" && _stations.GetOwningStation(uid) is { } station)
                kitchens.TryAdd(station, uid);
        }

        foreach (var spawn in kitchens.Values)
            SpawnAtPosition(Pet, Transform(spawn).Coordinates);
    }
}
