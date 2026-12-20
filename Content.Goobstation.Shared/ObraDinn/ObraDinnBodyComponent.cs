using Content.Shared.Humanoid.Markings;
using Content.Shared.Mobs;
using Robust.Shared.GameStates;
using Robust.Shared.Map;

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
}

/// <summary>
/// data for anyone around a player dying
/// </summary>
/// <param name="entity">uid</param>
/// <param name="location"> location</param>
/// <param name="name"> Indentity name</param>
/// <param name="mobState"> mobstate comp</param>
public struct ObraDinnWitness(EntityUid entity, EntityCoordinates location, string name, MobState mobState, MarkingSet marks)
{

    public readonly EntityUid Uid = entity;
    public readonly EntityCoordinates Loc = location;
    public readonly string Name = name;
    public readonly MobState MobState = mobState;
    public readonly MarkingSet Markings = marks;

    public ObraDinnWitness Copy()
    {
        return new ObraDinnWitness(Uid, Loc, Name, MobState, Markings);
    }
} // Quote: "Can i be a witness to my own death? I should think so, i was there".
