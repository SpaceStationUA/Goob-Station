using Content.Shared._Pirate.OverTemperature;
using Robust.Shared.Audio;
using System.Numerics;

namespace Content.Server._Pirate.OverTemperature;

[RegisterComponent]
public sealed partial class OverTemperatureComponent : Component
{
    /// <summary>
    /// Permitted operating temperature range in kelvin.
    /// </summary>
    [DataField("threshold")]
    public Vector2 OperationalTemperatureThreshold = new Vector2(213.15f, 473.15f);

    [DataField]
    public OverTemperatureStatus Status = OverTemperatureStatus.Okay;

    [DataField]
    public SoundSpecifier OverTemparatureAlertSound = new SoundPathSpecifier("/Audio/_Pirate/Nuclear/Machines/alarm_beep.ogg", AudioParams.Default.WithVolume(-10));

    [DataField]
    public SoundSpecifier CritTemparatureAlertSound = new SoundPathSpecifier("/Audio/_EinsteinEngines/Voice/IPC/beep_500.ogg", AudioParams.Default.WithVolume(-10));

    [DataField]
    public TimeSpan NextAlertTime = TimeSpan.Zero;

    [DataField]
    public TimeSpan IntervalAlertTime = TimeSpan.FromSeconds(3);

    [DataField]
    public bool TemperatureThresholdEnabled = true;
}
