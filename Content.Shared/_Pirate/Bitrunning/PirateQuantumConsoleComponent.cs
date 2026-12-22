// SPDX-License-Identifier: MIT

using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Bitrunning;

[RegisterComponent]
public sealed partial class PirateQuantumConsoleComponent : Component
{
    [DataField]
    public int Stars;

    [DataField]
    public string? ActiveDomain;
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
}

[Serializable, NetSerializable]
public sealed class PirateQuantumConsoleState : BoundUserInterfaceState
{
    public int Stars;
    public string? ActiveDomain;
    public int Occupants;
    public List<PirateQuantumConsoleDomainState> Domains = new();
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