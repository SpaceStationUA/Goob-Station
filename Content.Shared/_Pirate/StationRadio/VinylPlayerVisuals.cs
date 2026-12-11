// Ported from ss14Starlight/space-station-14 (StationRadio, 4529f6e).
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.StationRadio;

[Serializable, NetSerializable]
public enum VinylPlayerVisuals : byte
{
    Disc,

    LabelColor,

    SlotMask,
}

[Serializable, NetSerializable]
public enum VinylPlayerVisualLayers : byte
{
    Disc,
    Label,

    Display,
}
