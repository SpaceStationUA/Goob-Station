using Content.Shared.Alert;
using Content.Shared.FixedPoint;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.Shadowkin;

/// <summary>
/// Mirrors Starlight's Shadekin states so the same thresholds can be reused.
/// </summary>
[Serializable]
public enum ShadowkinLightState : byte
{
    Dark = 0,
    Low = 1,
    Annoying = 2,
    High = 3,
    Extreme = 4,
}

[RegisterComponent, NetworkedComponent]
public sealed partial class ShadowkinComponent : Component
{
    /// <summary>
    /// Light thresholds, ordered from darkest to brightest.
    /// Anything below the first threshold counts as <see cref="ShadowkinLightState.Dark"/>.
    /// </summary>
    [DataField]
    public SortedDictionary<FixedPoint2, ShadowkinLightState> LightThresholds = new()
    {
        { 0.7f, ShadowkinLightState.Low },
        { 0.8f, ShadowkinLightState.Annoying },
        { 5f, ShadowkinLightState.High },
        { 10f, ShadowkinLightState.Extreme },
    };

    [DataField]
    public ProtoId<AlertPrototype> LightAlert = "ShadowkinLight";

    [ViewVariables]
    public ShadowkinLightState LightState = ShadowkinLightState.Dark;

    [ViewVariables]
    public TimeSpan NextLightUpdate = TimeSpan.Zero;

    [ViewVariables]
    public bool LightInitialized;

    /// <summary>
    /// The prototype's passive damage cap. Dark light removes the cap so a Shadowkin can
    /// regenerate out of critical; the other states restore this value.
    /// </summary>
    [ViewVariables]
    public FixedPoint2 PassiveDamageCap = 20;

    /// <summary>
    /// Whether this system created the current night vision component.
    /// </summary>
    [ViewVariables]
    public bool GrantedNightVision;

    /// <summary>
    ///     Set the Black-Eye Color.
    /// </summary>
    [DataField]
    public Color BlackEyeColor = Color.Black;

    public Color OldEyeColor = Color.LimeGreen;

    /// <summary>
    /// Whether <see cref="OldEyeColor"/> has actually been captured from the body.
    /// Prevents restoring the placeholder default if no profile/eye color was loaded yet.
    /// </summary>
    [ViewVariables]
    public bool EyeColorCaptured;
}
