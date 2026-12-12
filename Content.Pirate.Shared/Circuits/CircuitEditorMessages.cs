// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Robust.Shared.Serialization;

namespace Content.Pirate.Shared.Circuits;

[Serializable, NetSerializable]
public enum CircuitEditorUiKey : byte
{
    Key
}

[Serializable, NetSerializable]
public sealed class CircuitEditorRequestMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class CircuitEditorState(CircuitData? data, uint revision) : BoundUserInterfaceMessage
{
    public readonly CircuitData? Data = data;
    public readonly uint Revision = revision;
}

/// <summary>Gate indices are valid only for the layout the user saw.</summary>
[Serializable, NetSerializable]
public abstract class CircuitEditMessage : BoundUserInterfaceMessage
{
    public uint Revision;
}

/// <summary>
/// Clears the entire circuit.
/// </summary>
[Serializable, NetSerializable]
public sealed class CircuitEditorClearMessage : CircuitEditMessage;

/// <summary>
/// Imports a complete circuit, clearing whatever was there before.
/// </summary>
[Serializable, NetSerializable]
public sealed class CircuitEditorImportMessage(CircuitData data) : CircuitEditMessage
{
    public readonly CircuitData Data = data;
}

/// <summary>
/// Try to add a new gate to the circuit.
/// </summary>
[Serializable, NetSerializable]
public sealed class CircuitEditorAddGateMessage(CircuitGate gate) : CircuitEditMessage
{
    public readonly CircuitGate Gate = gate;
}

/// <summary>
/// Move a 0-indexed gate to a position in the editor.
/// </summary>
[Serializable, NetSerializable]
public sealed class CircuitEditorMoveGateMessage(int index, Vector2 pos) : CircuitEditMessage
{
    public readonly int Index = index;
    public readonly Vector2 Pos = pos;
}

/// <summary>
/// Remove a gate with a given 0-based array index.
/// </summary>
[Serializable, NetSerializable]
public sealed class CircuitEditorRemoveGateMessage(int index) : CircuitEditMessage
{
    public readonly int Index = index;
}

/// <summary>
/// Link a gate input index to the nth input for a given gate output index.
/// For a circuit output port (negative value for input) n will be 0.
/// </summary>
[Serializable, NetSerializable]
public sealed class CircuitEditorLinkMessage(CircuitIndex input, CircuitIndex index, int n) : CircuitEditMessage
{
    public readonly CircuitIndex Input = input;
    public readonly CircuitIndex Index = index;
    public readonly int N = n;
}

/// <summary>
/// Unlink the nth input of a gate output index.
/// For a circuit output port (negative value for index) n will be 0.
/// </summary>
[Serializable, NetSerializable]
public sealed class CircuitEditorUnlinkMessage(CircuitIndex index, int n) : CircuitEditMessage
{
    public readonly CircuitIndex Index = index;
    public readonly int N = n;
}
