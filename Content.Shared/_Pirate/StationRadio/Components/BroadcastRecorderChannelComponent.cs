// Ported from ss14Starlight/space-station-14 (StationRadio, 4529f6e).
namespace Content.Shared._Pirate.StationRadio.Components;

/// <summary>
/// Associates a broadcast recorder channel with its recorder.
/// </summary>
[RegisterComponent]
public sealed partial class BroadcastRecorderChannelComponent : Component
{
    [ViewVariables]
    public EntityUid Recorder;
}
