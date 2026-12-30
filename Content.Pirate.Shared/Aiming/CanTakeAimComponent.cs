using System.Collections.Generic;
using Content.Shared.Damage;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Serialization.Manager.Attributes;

namespace Content.Pirate.Shared.Aiming;

/// <summary>
/// Allows the weapon entity to be used to aim at other entities.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(fieldDeltas: true)]
public sealed partial class CanTakeAimComponent : Component
{
    public bool IsAiming = false;
    public EntityUid? User = null;
    public double AimStartFrame = 0;
    public List<EntityUid> AimingAt = new();
    public MapCoordinates? AimTargetCoordinates;

    /// <summary>
    /// Synced so a new owner of the weapon sees the remaining cooldown on their client.
    /// </summary>
    [AutoNetworkedField]
    public TimeSpan NextAimTime;

    /// <summary>
    /// Set while an aimed shot is being attempted, so the cooldown is applied only when
    /// <see cref="Content.Shared.Weapons.Ranged.Events.AmmoShotEvent"/> confirms a shot was fired.
    /// </summary>
    public bool PendingAimedShot;

    /// <summary>
    /// How long does it take for your shot to fully "charge" in seconds
    /// </summary>
    [DataField] public float MaxAimTime = 5f;

    /// <summary>
    /// Maximal damage boost you can get from aiming
    /// </summary>
    [DataField] public short MaxDamageMultiplier = 2;

    /// <summary>
    /// How far the target must move from the position where aiming started to trigger the aimed shot.
    /// </summary>
    [DataField] public float MoveDistanceThreshold = 1f;

    /// <summary>
    /// Maximum distance at which the aimer can keep aiming at a target.
    /// </summary>
    [DataField] public float AimRange = 6f;

    /// <summary>
    /// Delay in seconds before the weapon can start aiming again after firing an aimed shot.
    /// </summary>
    [DataField] public float AimCooldown = 3f;
}
