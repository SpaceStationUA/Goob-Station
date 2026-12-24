// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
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
    public bool Monitor;

    [DataField]
    public bool Broadcast;

    public string? ActiveDomain;
    public bool Randomized;
    public bool Completed;
    public TimeSpan NextRefresh;
}

[Serializable, NetSerializable]
public enum PirateQuantumConsoleUiKey : byte
{
    Key,
}

// Both sides use the same catalogue. Only the current selection and changing data go over the wire.
public sealed record PirateQuantumConsoleDomainState(
    string Id,
    string Name,
    string Desc,
    int Difficulty,
    int Cost,
    int Reward,
    EntProtoId RewardCrate)
{
    public static readonly IReadOnlyList<PirateQuantumConsoleDomainState> Domains = new PirateQuantumConsoleDomainState[]
    {
        new("gondola_asteroid", "pirate-quantum-domain-gondola", "pirate-quantum-domain-gondola-desc",
            0, 0, 1, "PirateLootCrateDecrypted"),
        new("xeno_nest", "pirate-quantum-domain-xeno", "pirate-quantum-domain-xeno-desc",
            1, 1, 3, "PirateLootCrateDecryptedXeno"),
    };

    public int RequiredStars => Difficulty switch
    {
        0 => 0,
        1 => 1,
        2 => 5,
        3 => 10,
        _ => int.MaxValue,
    };

    public bool CanLoad(int stars) => stars >= RequiredStars && stars >= Cost;
}

[Serializable, NetSerializable]
public sealed record PirateQuantumConsoleClientState(string Pilot, string Avatar, float Health,
    float Brute, float Burn, float Toxin, float Oxy);

[Serializable, NetSerializable]
public sealed class PirateQuantumConsoleState : BoundUserInterfaceState
{
    public int Stars;
    public string? ActiveDomain;
    public bool Broadcast;
    public bool Randomized;
    public bool Completed;
    public bool ShuttingDown;
    public bool Monitor;
    public bool Busy;
    public List<PirateQuantumConsoleClientState> Clients = new();
}

[Serializable, NetSerializable]
public sealed class PirateQuantumConsoleSetDomainMessage(string id) : BoundUserInterfaceMessage
{
    public readonly string Id = id;
}

[Serializable, NetSerializable]
public sealed class PirateQuantumConsoleStopDomainMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class PirateQuantumConsoleRandomizeMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class PirateQuantumConsoleBroadcastMessage(bool enabled) : BoundUserInterfaceMessage
{
    public readonly bool Enabled = enabled;
}

[Serializable, NetSerializable]
public sealed class PirateQuantumConsoleRefreshMessage : BoundUserInterfaceMessage;

public readonly record struct PirateQuantumAvatarHealthChangedEvent;
