// Ported from ss14Starlight/space-station-14 (StationRadio, 4529f6e).
using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.StationRadio.Components;

[RegisterComponent, NetworkedComponent]
public sealed partial class StationRadioMixerComponent : Component
{
    /// <summary>
    /// Whether the mixer needs power to change anything.
    /// </summary>
    [DataField]
    public bool RequiresPower = true;
}
