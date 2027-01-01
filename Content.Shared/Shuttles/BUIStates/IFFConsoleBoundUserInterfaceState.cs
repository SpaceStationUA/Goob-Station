// SPDX-License-Identifier: MIT

using Content.Shared.Shuttles.Components;
using Robust.Shared.Serialization;

namespace Content.Shared.Shuttles.BUIStates;

[Serializable, NetSerializable]
public sealed class IFFConsoleBoundUserInterfaceState : BoundUserInterfaceState
{
    public IFFFlags AllowedFlags;
    public IFFFlags Flags;
    public string? Name; // Pirate
    public Color Color; // Pirate
}

[Serializable, NetSerializable]
public enum IFFConsoleUiKey : byte
{
    Key,
}