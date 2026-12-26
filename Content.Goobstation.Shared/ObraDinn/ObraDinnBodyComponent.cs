using Content.Shared.Humanoid.Markings;
using Content.Shared.Mobs;
using Robust.Shared.GameStates;
using Robust.Shared.Map;

namespace Content.Goobstation.Shared.ObraDinn;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ObraDinnBodyComponent : Component
{

    /// <summary>
    /// range of witnesses we store
    /// </summary>
    [DataField]
    public float WitnessRange = 4f;

    // Pirate: witness data and exact time belong to the current round, not saved grids.
    public readonly List<ObraDinnWitness> Witnesses = new();
    public TimeSpan TimeOfDeath;

    /// <summary>
    /// Where it happened
    /// </summary>
    // Pirate: the scene can outlive its grid. Keep the network ID for this round only.
    [AutoNetworkedField]
    public NetCoordinates? Location;

    /// <summary>
    /// Map where it happened
    /// </summary>
    [AutoNetworkedField]
    public MapId? Map;
}

// Pirate: position and facing are relative to the same grid, even on a rotating shuttle.
public readonly record struct ObraDinnWitness(
    EntityUid Uid,
    EntityCoordinates Loc,
    Angle Rotation,
    string Name,
    MobState MobState,
    MarkingSet? Markings);
