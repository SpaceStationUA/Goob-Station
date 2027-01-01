using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.Hostage;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class HostageComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid Taker;

    [DataField, AutoNetworkedField]
    public EntityUid Gun;

    public EntityUid? Effect;
    public bool WasSurrendering;
}
