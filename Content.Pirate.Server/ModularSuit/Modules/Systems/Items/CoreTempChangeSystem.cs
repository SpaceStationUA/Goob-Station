// Adapted from wega-team/ss14-wega, CoreAnomChangeTempSystem.
using Content.Server.Atmos.EntitySystems;

namespace Content.Pirate.Server.ModularSuit;

[RegisterComponent]
public sealed partial class CoreTempChangeComponent : Component
{
    [DataField(required: true)]
    public float TempChangePerSecond;
}

public sealed partial class CoreTempChangeSystem : EntitySystem
{
    [Dependency] private readonly AtmosphereSystem _atmosphere = default!;

    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<CoreTempChangeComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var core, out var transform))
        {
            if (_atmosphere.GetTileMixture((uid, transform), excite: true) is { Immutable: false } mixture)
                mixture.Temperature += core.TempChangePerSecond * frameTime;
        }
    }
}
