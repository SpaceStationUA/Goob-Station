using System.Collections.Generic;
using Robust.Shared.GameObjects;
using Robust.Shared.Serialization.Manager.Attributes;

namespace Content.Pirate.Shared.Aiming;

/// <summary>
/// Component that is added to an entity when it is aimed at by another entity.
/// It is used to add alert and process OnAimingTargetMoveEvent
/// </summary>
[RegisterComponent]
public sealed partial class OnSightComponent : Component
{
    /// <summary>
    /// List of guns uids that are aiming at this entity.
    /// </summary>
    [DataField] public List<EntityUid> AimedAtWith = new();

    /// <summary>
    /// List of actual players that are aiming at this entity.
    /// </summary>
    [DataField] public List<EntityUid> AimedAtBy = new();

    /// <summary>
    /// Puller that was aiming at this entity when they started pulling it.
    /// Suppresses aimed shots from every aimer while the target is being dragged.
    /// </summary>
    public EntityUid? AimingPuller;
}
