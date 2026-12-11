// Ported from ss14Starlight/space-station-14 (StationRadio, 4529f6e).
using Content.Shared.Cargo.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Shared._Pirate.StationRadio.Components;

[RegisterComponent]
public sealed partial class RadioAdvertComponent : Component
{
    [DataField]
    public int RewardPerListener = 25;

    [DataField]
    public int MaxReward = 500;

    /// <summary>
    /// Department account the money goes to.
    /// </summary>
    [DataField]
    public ProtoId<CargoAccountPrototype> Account = "Service";
}
