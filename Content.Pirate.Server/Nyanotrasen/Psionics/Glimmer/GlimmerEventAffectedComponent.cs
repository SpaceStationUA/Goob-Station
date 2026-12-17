namespace Content.Server.Psionics.Glimmer;

/// <summary>
/// Entities affected by a glimmer event (spawned mobs, probers, awakened psionics).
/// The event's glimmer disturbance is split between them.
/// </summary>
[RegisterComponent]
public sealed partial class GlimmerEventAffectedComponent : Component
{
    public HashSet<EntityUid> Entities = new();

    /// <summary>
    /// Unclaimed ghost role spawners created by this rule, each reserving a share of disturbance.
    /// </summary>
    public HashSet<EntityUid> PendingSpawners = new();

    /// <summary>
    /// Disturbance waiting for an affected entity to be created.
    /// </summary>
    public double PendingAmount;
}
