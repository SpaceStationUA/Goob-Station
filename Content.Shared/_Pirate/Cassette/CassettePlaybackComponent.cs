namespace Content.Shared._Pirate.Cassette;

/// <summary>Links the audio entity to the cassette player for the lifetime of the track.</summary>
[RegisterComponent]
public sealed partial class CassettePlaybackComponent : Component
{
    [DataField]
    public EntityUid Player;
}
