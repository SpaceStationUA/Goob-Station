using Robust.Shared.Serialization;

namespace Content.Pirate.Shared.Brimdemon;

[Serializable, NetSerializable]
public enum BrimdemonVisuals : byte
{
    State,
}

[Serializable, NetSerializable]
public enum BrimdemonVisualState : byte
{
    Idle,
    Charging,
    Firing,
    Dead,
}
