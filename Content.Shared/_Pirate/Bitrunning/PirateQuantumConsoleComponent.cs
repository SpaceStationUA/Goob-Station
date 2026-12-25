// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Bitrunning;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class PirateQuantumConsoleComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool Connected;

    [DataField]
    public bool Monitor;

    [DataField]
    public bool Broadcast;

    public EntityUid? Server;
    public string? ActiveDomain;
    public bool Randomized;
    public bool Completed;
    public readonly Dictionary<EntityUid, TimeSpan> NextRefresh = new();
    public TimeSpan NextBroadcast;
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
    string Gear = "PirateBitrunnerAvatarGear")
{
    public static readonly IReadOnlyList<PirateQuantumConsoleDomainState> Domains = new PirateQuantumConsoleDomainState[]
    {
        new("gondola_asteroid", "pirate-quantum-domain-gondola", "pirate-quantum-domain-gondola-desc", 0, 0, 1),
        new("beach_bar", "pirate-quantum-domain-beach", "pirate-quantum-domain-beach-desc", 0, 0, 1),
        new("breeze_bay", "pirate-quantum-domain-breeze", "pirate-quantum-domain-breeze-desc", 0, 0, 3),
        new("grasslands_hunt", "pirate-quantum-domain-grasslands", "pirate-quantum-domain-grasslands-desc", 0, 0, 1),
        new("vaporwave", "pirate-quantum-domain-vapor", "pirate-quantum-domain-vapor-desc", 0, 20, 6),
        new("clown_planet", "pirate-quantum-domain-clown", "pirate-quantum-domain-clown-desc", 1, 1, 3, "PirateBitrunnerClownGear"),
        new("heretic_hunt", "pirate-quantum-domain-heretic", "pirate-quantum-domain-heretic-desc", 1, 1, 3, "PirateBitrunnerHereticGear"),
        new("meta_central", "pirate-quantum-domain-meta", "pirate-quantum-domain-meta-desc", 1, 1, 3, "PirateBitrunnerSecurityGear"),
        new("pipedream", "pirate-quantum-domain-pipes", "pirate-quantum-domain-pipes-desc", 1, 1, 3),
        new("stairs_and_cliffs", "pirate-quantum-domain-glacier", "pirate-quantum-domain-glacier-desc", 1, 1, 4, "PirateBitrunnerIceClimberGear"),
        new("xeno_nest", "pirate-quantum-domain-xeno", "pirate-quantum-domain-xeno-desc", 1, 1, 3),
        Nova("abductor_ship", 2, 2, 4, "PirateBitrunnerAbductorGear"),
        Nova("ash_drake", 2, 2, 4),
        Nova("blood_drunk_miner", 2, 2, 4),
        Nova("fredingtonfastingbear", 2, 2, 4),
        Nova("pirates", 2, 2, 4),
        Nova("psyker_shuffle", 2, 1, 5, "PirateBitrunnerPsykerGear"),
        Nova("psyker_zombies", 2, 2, 5, "PirateBitrunnerPsykerGear"),
        Nova("syndicate_assault", 2, 2, 4),
        Nova("ancient_milsim", 3, 3, 5, "PirateBitrunnerMilsimGear"),
        Nova("bubblegum", 3, 3, 5),
        Nova("colossus", 3, 3, 5),
        Nova("hierophant", 3, 3, 5),
        Nova("island_brawl", 3, 3, 5, "PirateBitrunnerIslandGear"),
        Nova("wendigo", 3, 3, 5),
    };

    private static PirateQuantumConsoleDomainState Nova(string id, int difficulty, int cost, int reward,
        string gear = "PirateBitrunnerAvatarGear")
        => new(id, $"pirate-quantum-domain-{id}", $"pirate-quantum-domain-{id}-desc", difficulty, cost, reward, gear);

    public bool CanLoad(int stars) => stars >= Cost;
    public bool CanViewName(int stars) => Cost <= stars + 5;
    public bool CanViewReward(int scanner, int stars) => Difficulty <= scanner && Cost <= stars + 3;
}

[Serializable, NetSerializable]
public sealed record PirateQuantumConsoleClientState(string Pilot, string Avatar, float Health,
    float Brute, float Burn, float Toxin, float Oxy, NetEntity? CameraTarget);

[Serializable, NetSerializable]
public sealed class PirateQuantumWatchMessage(NetEntity? avatar) : BoundUserInterfaceMessage
{
    public readonly NetEntity? Avatar = avatar;
}

[Serializable, NetSerializable]
public sealed class PirateQuantumCameraMessage(NetEntity? camera, string avatar = "") : BoundUserInterfaceMessage
{
    public readonly NetEntity? Camera = camera;
    public readonly string Avatar = avatar;
}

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
    public int RemainingAvatars;
    public int Scanner = 1;
    public Dictionary<string, string> Grades = new();
}

// UI states are replicated to nearby clients. Only actual viewers receive the roster.
[Serializable, NetSerializable]
public sealed class PirateQuantumRosterMessage : BoundUserInterfaceMessage
{
    public readonly List<PirateQuantumConsoleClientState> Clients = new();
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
public sealed class PirateQuantumConsoleRefreshMessage(bool rosterOnly = false) : BoundUserInterfaceMessage
{
    public readonly bool RosterOnly = rosterOnly;
}

public readonly record struct PirateQuantumAvatarHealthChangedEvent;
