using Robust.Shared.Map;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Bitrunning;

[RegisterComponent]
public sealed partial class PirateNetpodComponent : Component
{
}

[RegisterComponent]
public sealed partial class PirateBitrunningSessionComponent : Component
{
    [DataField]
    public EntityCoordinates ReturnCoordinates;

    [DataField]
    public string? DomainId;

    [DataField]
    public EntityUid? Console;

    [DataField]
    public EntityUid? Avatar;
}

[RegisterComponent]
public sealed partial class PirateBitrunningExitMarkerComponent : Component
{
}

[RegisterComponent]
public sealed partial class PirateBitrunningDeliveryPointComponent : Component
{
}

[RegisterComponent]
public sealed partial class PirateBitrunningCrateComponent : Component
{
}

[RegisterComponent]
public sealed partial class PirateQuantumServerComponent : Component
{
}

[RegisterComponent]
public sealed partial class PirateBitrunningSpawnMarkerComponent : Component
{
}
