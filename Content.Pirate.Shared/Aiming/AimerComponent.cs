using System.Collections.Generic;
using Robust.Shared.GameObjects;

namespace Content.Pirate.Shared.Aiming;

/// <summary>
/// Added to an entity while it is aiming with one or more weapons.
/// Used to detect when the aimer moves away from their target.
/// </summary>
[RegisterComponent]
public sealed partial class AimerComponent : Component
{
    public readonly List<EntityUid> AimingWith = new();
}
