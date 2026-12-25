// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Content.Server._Pirate.AntagTricks;

[RegisterComponent]
public sealed partial class GrenadeGorillaComponent : Component;

/// <summary>Limit grenade spawns without affecting wizard summons or normal gorillas.</summary>
public sealed class ApeGrenadeSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<GrenadeGorillaComponent, MapInitEvent>(OnSpawn);
    }

    private void OnSpawn(Entity<GrenadeGorillaComponent> gorilla, ref MapInitEvent args)
    {
        var count = 0;
        var query = AllEntityQuery<GrenadeGorillaComponent>();
        while (query.MoveNext(out _, out _))
        {
            if (++count <= 6)
                continue;

            QueueDel(gorilla);
            return;
        }
    }
}
