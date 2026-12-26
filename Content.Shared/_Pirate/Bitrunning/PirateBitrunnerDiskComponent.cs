using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._Pirate.Bitrunning;

[RegisterComponent, NetworkedComponent]
public sealed partial class PirateBitrunnerDiskComponent : Component
{
    [DataField]
    public List<EntProtoId> Choices = new();

    [DataField]
    public bool IsProgram;

    [DataField]
    public int Selected = -1;
}
