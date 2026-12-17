namespace Content.Server.Psionics.Glimmer;

/// <summary>
/// Entities affected by a glimmer event (spawned mobs, probers, awakened psionics).
/// The event's glimmer disturbance is split between them.
/// </summary>
[RegisterComponent]
public sealed partial class GlimmerEventAffectedComponent : Component
{
    public HashSet<EntityUid> Entities = new();
}
