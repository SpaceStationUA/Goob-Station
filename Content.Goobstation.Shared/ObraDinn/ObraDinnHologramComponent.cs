using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Goobstation.Shared.ObraDinn;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ObraDinnHologramComponent : Component
{
    // Pirate: clients need the sprite prototype, never the answer to the investigation.
    [AutoNetworkedField]
    public EntProtoId? SpritePrototype;

    /// <summary>
    /// real name of the hologram
    /// </summary>
    [DataField]
    public string RealName = "unknown";

    /// <summary>
    /// distance for listening
    /// </summary>
    [DataField]
    public float MinDistance = 5f;

    /// <summary>
    /// Sound when the echo appears, is identified or fades.
    /// </summary>
    [DataField]
    public SoundPathSpecifier? Sound = new SoundPathSpecifier("/Audio/Items/hiss.ogg");

    /// <summary>
    /// Effect when the echo appears, is identified or fades.
    /// </summary>
    [DataField]
    public string SpawnEffect = "PuddleSparkle";
}
