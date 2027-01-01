using Robust.Shared.GameStates;
using Robust.Shared.Map;

namespace Content.Goobstation.Shared.ObraDinn;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ObraDinnClockComponent : Component
{
    /// <summary>
    /// Lifetime of echoes in seconds.
    /// </summary>
    // Pirate: allow more time to identify witnesses.
    [DataField]
    public float Lifetime = 45f;

    /// <summary>
    /// Maximum distance from the scene for activation.
    /// </summary>
    [DataField]
    public float DistanceFromCrimeScene = 3f;

    // Pirate: hide the exact distance near the scene.
    [DataField]
    public float CloseDistance = 7f;

    /// <summary>
    /// Earliest time the clock can be used again.
    /// </summary>
    public TimeSpan Cooldown;
    [DataField]
    public TimeSpan CooldownTime = TimeSpan.FromSeconds(1);

    // Pirate: only the server needs the witness list and death time.
    public readonly List<ObraDinnWitness> Witnesses = new();
    public TimeSpan TimeOfDeath;

    // Pirate: the scene can outlive its grid. Keep the network ID for this round only.
    [AutoNetworkedField]
    public NetCoordinates? Location = null;
    [AutoNetworkedField]
    public MapId? Map = null;
}
