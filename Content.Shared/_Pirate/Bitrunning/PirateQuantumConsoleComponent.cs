using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Bitrunning;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class PirateQuantumConsoleComponent : Component
{
    [DataField]
    public int Stars;

    [DataField, AutoNetworkedField]
    public bool Connected;

    [DataField]
    public string? ActiveDomain;

    [DataField]
    public bool Broadcast;

    [DataField]
    public bool Randomized;
}

[Serializable, NetSerializable]
public enum PirateQuantumConsoleUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class PirateQuantumConsoleDomainState
{
    public string Id = string.Empty;
    public string Name = string.Empty;
    public string Desc = string.Empty;
    public int Difficulty;
    public int Cost;
    public int Reward;
    public bool Modular;
    public bool HasSecondaryObjectives;
    public bool AnnounceGhosts;
}

[Serializable, NetSerializable]
public sealed class PirateQuantumConsoleClientState
{
    public string Pilot = string.Empty;
    public string Avatar = string.Empty;
    public float Health;
    public float Brute;
    public float Burn;
    public float Toxin;
    public float Oxy;
}

[Serializable, NetSerializable]
public sealed class PirateQuantumConsoleState : BoundUserInterfaceState
{
    public int Stars;
    public string? ActiveDomain;
    public bool Broadcast;
    public bool Randomized;
    public int Occupants;
    public List<PirateQuantumConsoleDomainState> Domains = new();
    public List<PirateQuantumConsoleClientState> Clients = new();
}

[Serializable, NetSerializable]
public sealed class PirateQuantumConsoleSetDomainMessage(string id) : BoundUserInterfaceMessage
{
    public readonly string Id = id;
}

[Serializable, NetSerializable]
public sealed class PirateQuantumConsoleStopDomainMessage : BoundUserInterfaceMessage
{
}

[Serializable, NetSerializable]
public sealed class PirateQuantumConsoleRandomizeMessage : BoundUserInterfaceMessage
{
}

[Serializable, NetSerializable]
public sealed class PirateQuantumConsoleBroadcastMessage : BoundUserInterfaceMessage
{
}

[Serializable, NetSerializable]
public sealed class PirateQuantumConsoleRefreshMessage : BoundUserInterfaceMessage
{
}
