using Robust.Shared.GameStates;

namespace Content.Shared.Psionics.Glimmer;

/// <summary>
/// Shows the total glimmer disturbance of the sources around the holder.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class DisturbanceDetectorComponent : Component
{
    /// <summary>
    /// How far the detector feels disturbance, in tiles.
    /// </summary>
    [DataField]
    public float Range = 20f;

    /// <summary>
    /// Distance attenuation factor: reading = glimmer / (1 + attenuation * distance)^2.
    /// </summary>
    [DataField]
    public float Attenuation = 0.04f;

    /// <summary>
    /// How often the reading updates while the detector is on.
    /// </summary>
    [DataField]
    public TimeSpan Interval = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Current disturbance reading, shown next to the item in hand.
    /// </summary>
    [ViewVariables, AutoNetworkedField]
    public float Reading;

    [ViewVariables]
    public TimeSpan NextScan;
}
