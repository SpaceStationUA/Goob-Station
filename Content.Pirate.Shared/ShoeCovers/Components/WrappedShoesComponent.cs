using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Pirate.Shared.ShoeCovers.Components;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class WrappedShoesComponent : Component
{

    [DataField]
    public float Distance;

    [DataField(required: true)]
    public float MaxDistance;

    [DataField, AutoNetworkedField]
    public SoundSpecifier? UnwrapSound;

    [DataField, AutoNetworkedField]
    public EntProtoId? UnwrapTrash;

    [DataField(required: true), AutoNetworkedField]
    public string OverlaySprite = string.Empty;

    [DataField]
    public bool AddedWearerGrant;

    [DataField]
    public bool CreatedGrantComponent;
}
