using Robust.Shared.Audio;

namespace Content.Server._Pirate.PowerToggle;

[RegisterComponent]
public sealed partial class TogglePowerComponent : Component
{
    [DataField]
    public TimeSpan ToggleInterval = TimeSpan.FromSeconds(2);

    [DataField("altMode")]
    public bool AltModeEnabled = true;

    public TimeSpan NextToggle;

    [DataField]
    public SoundSpecifier? TurnOnSound = new SoundPathSpecifier("/Audio/_Pirate/Machine/terminal_on.ogg")
    {
        Params = AudioParams.Default.WithVariation(0.05f)
    };

    [DataField]
    public SoundSpecifier? TurnOffSound = new SoundPathSpecifier("/Audio/_Pirate/Machine/terminal_off.ogg")
    {
        Params = AudioParams.Default.WithVariation(0.05f)
    };
}

[ByRefEvent]
public record struct AttemptTogglePowerEvent(bool Powered, bool Cancelled = false);
