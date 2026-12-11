// Ported from ss14Starlight/space-station-14 (StationRadio, 4529f6e).
using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.StationRadio.Components;

[RegisterComponent, NetworkedComponent]
public sealed partial class VinylComponent : Component
{
    /// <summary>
    /// What song should be played when the vinyl is played
    /// </summary>
    [DataField] public SoundPathSpecifier? Song;

    /// <summary>
    /// Color of the disc label, used to tint the disc shown on the player.
    /// </summary>
    [DataField] public Color LabelColor = Color.White;

}
