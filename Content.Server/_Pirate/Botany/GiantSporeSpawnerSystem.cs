// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Prototypes;

namespace Content.Server._Pirate.Botany;

/// <summary>
/// Both the mother and Fungalin use this gate before initializing a new mob
/// or registering its ghost role. Captured spores still occupy a slot.
/// </summary>
[RegisterComponent]
public sealed partial class GiantSporeSpawnerComponent : Component
{
    [DataField]
    public EntProtoId Spore = "GiantSpore";

    [DataField(required: true)]
    public int MaxPerMap;
}

[RegisterComponent]
public sealed partial class GiantMushroomPopulationComponent : Component;

public sealed class GiantSporeSpawnerSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<GiantSporeSpawnerComponent, MapInitEvent>(OnInit);
    }

    private void OnInit(Entity<GiantSporeSpawnerComponent> ent, ref MapInitEvent args)
    {
        QueueDel(ent);
        var origin = Transform(ent);
        var remaining = ent.Comp.MaxPerMap;
        var query = AllEntityQuery<GiantMushroomPopulationComponent, TransformComponent>();
        while (query.MoveNext(out _, out var transform))
        {
            if (transform.MapID == origin.MapID && --remaining <= 0)
                return;
        }

        if (remaining > 0)
            SpawnAtPosition(ent.Comp.Spore, origin.Coordinates);
    }
}
