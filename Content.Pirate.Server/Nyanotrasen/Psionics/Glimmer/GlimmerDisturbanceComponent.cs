namespace Content.Server.Psionics.Glimmer;

/// <summary>
/// Tracks how much glimmer disturbance one entity (a psionic, artifact, anomaly, altar, ...) caused.
/// <see cref="Amount"/> decays toward zero over time.
/// </summary>
[RegisterComponent]
public sealed partial class GlimmerDisturbanceComponent : Component
{
    /// <summary>
    /// Net disturbance of this entity. Positive numbers go toward zero as well as negative ones.
    /// </summary>
    [ViewVariables]
    public double Amount;

    /// <summary>
    /// Time of the last decay step, so the next one can use the real elapsed time.
    /// </summary>
    [ViewVariables]
    public TimeSpan LastUpdate;
}
