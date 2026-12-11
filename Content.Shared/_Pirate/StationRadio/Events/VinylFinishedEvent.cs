// Ported from ss14Starlight/space-station-14 (StationRadio, 4529f6e).
namespace Content.Shared._Pirate.StationRadio.Events;

/// <summary>
/// Raised on a vinyl player when a vinyl is finished.
/// </summary>
[ByRefEvent]
public record struct VinylFinishedEvent(EntityUid Player);
