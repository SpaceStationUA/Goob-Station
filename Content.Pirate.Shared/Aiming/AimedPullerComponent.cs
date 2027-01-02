using Robust.Shared.GameObjects;

namespace Content.Pirate.Shared.Aiming;

/// <summary>
/// Marks a target as being dragged by a puller who was aiming at it when the pull started.
/// Suppresses aimed shots from every aimer until that pull stops.
/// </summary>
[RegisterComponent]
public sealed partial class AimedPullerComponent : Component
{
    public EntityUid Puller;
}
