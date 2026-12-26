using Content.Shared.Humanoid.Markings;
using Content.Shared.Mobs;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Goobstation.Shared.ObraDinn;

[RegisterComponent, NetworkedComponent,AutoGenerateComponentState]
public sealed partial class ObraDinnBodyComponent : Component
{

    /// <summary>
    /// range of witnesses we store
    /// </summary>
    [DataField]
    public float WitnessRange = 4f;

    /// <summary>
    /// witnesses data stored
    /// </summary>
    [DataField]
    public List<ObraDinnWitness> Witnesses = new List<ObraDinnWitness>();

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

    /// <summary>
    /// When the snapshot (death) occurred.
    /// </summary>
    public TimeSpan TimeOfDeath;
}

/// <summary>
/// data for anyone around a player dying
/// </summary>
/// <param name="entity">uid</param>
/// <param name="location"> location</param>
/// <param name="name"> Indentity name</param>
/// <param name="mobState"> mobstate comp</param>
/// <param name="rotation"> facing direction at time of death</param>
public struct ObraDinnWitness(EntityUid entity, EntityCoordinates location, string name, MobState mobState, MarkingSet marks, Angle rotation)
{

    public readonly EntityUid Uid = entity;
    public readonly EntityCoordinates Loc = location;
    public readonly string Name = name;
    public readonly MobState MobState = mobState;
    public readonly MarkingSet Markings = marks;
    /// <summary>
    /// Facing direction of the entity at time of death, used to orient the echo.
    /// </summary>
    public readonly Angle Rotation = rotation;

    public ObraDinnWitness Copy()
    {
        return new ObraDinnWitness(Uid, Loc, Name, MobState, Markings, Rotation);
    }
} // Quote: "Can i be a witness to my own death? I should think so, i was there".
