using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.Bitrunning;

[RegisterComponent, NetworkedComponent]
public sealed partial class PirateBitrunnerDiskComponent : Component
{
    [DataField]
    public List<string> Choices = new();

    [DataField]
    public string? Selected;
}
