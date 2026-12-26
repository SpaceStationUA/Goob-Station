using Robust.Shared.GameStates;
using Robust.Shared.Map;

namespace Content.Goobstation.Shared.ObraDinn;

[RegisterComponent,NetworkedComponent,AutoGenerateComponentState]
public sealed partial class ObraDinnClockComponent : Component
{
    /// <summary>
    /// how long holograms last
    /// </summary>
    // Pirate: ObraDinn clock enhancements — increased from 30 to 45 seconds.
    [DataField]
    public float Lifetime = 45f;

    /// <summary>
    /// how close you need to be the  murder scene to activate
    /// </summary>
    [DataField]
    public float DistanceFromCrimeScene = 2f;

    /// <summary>
    /// For Internal cooldown
    /// </summary>
    [DataField]
    public TimeSpan Cooldown = TimeSpan.Zero;
    [DataField]
    public TimeSpan CooldownTime = TimeSpan.FromSeconds(1);

    /// <summary>
    /// data from the victim
    /// </summary>
    [DataField]
    public List<ObraDinnWitness> Witnesses = new List<ObraDinnWitness>();
    // Pirate: the scene can outlive its grid. Keep the network ID for this round only.
    [AutoNetworkedField]
    public NetCoordinates? Location = null;
    [AutoNetworkedField]
    public MapId? Map = null;

    /// <summary>
    /// When the snapshot (death) occurred.
    /// </summary>
    [AutoNetworkedField]
    public TimeSpan TimeOfDeath;
}
