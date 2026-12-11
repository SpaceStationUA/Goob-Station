// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Robust.Shared.Serialization;

namespace Content.Pirate.Shared.Circuits;

[Serializable, NetSerializable]
public enum CircuitEditorUiKey : byte
{
    Key
}

/// <summary>
/// State for the circuit editor BUI.
/// The server publishes a new state after accepting each edit.
/// </summary>
[Serializable, NetSerializable]
public sealed class CircuitEditorState(CircuitData? data) : BoundUserInterfaceState
{
    public readonly CircuitData? Data = data;
}

/// <summary>
/// Clears the entire circuit.
/// </summary>
[Serializable, NetSerializable]
public sealed class CircuitEditorClearMessage : BoundUserInterfaceMessage;

/// <summary>
/// Imports a complete circuit, clearing whatever was there before.
/// </summary>
[Serializable, NetSerializable]
public sealed class CircuitEditorImportMessage(CircuitData data) : BoundUserInterfaceMessage
{
    public readonly CircuitData Data = data;
}

/// <summary>
/// Try to add a new gate to the circuit.
/// </summary>
[Serializable, NetSerializable]
public sealed class CircuitEditorAddGateMessage(CircuitGate gate) : BoundUserInterfaceMessage
{
    public readonly CircuitGate Gate = gate;
}

/// <summary>
/// Move a 0-indexed gate to a position in the editor.
/// </summary>
[Serializable, NetSerializable]
public sealed class CircuitEditorMoveGateMessage(int index, Vector2 pos) : BoundUserInterfaceMessage
{
    public readonly int Index = index;
    public readonly Vector2 Pos = pos;
}

/// <summary>
/// Remove a gate with a given 0-based array index.
/// </summary>
[Serializable, NetSerializable]
public sealed class CircuitEditorRemoveGateMessage(int index) : BoundUserInterfaceMessage
{
    public readonly int Index = index;
}

/// <summary>
/// Link a gate input index to the nth input for a given gate output index.
/// For a circuit output port (negative value for input) n will be 0.
/// </summary>
[Serializable, NetSerializable]
public sealed class CircuitEditorLinkMessage(CircuitIndex input, CircuitIndex index, int n) : BoundUserInterfaceMessage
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
public sealed class CircuitEditorUnlinkMessage(CircuitIndex index, int n) : BoundUserInterfaceMessage
{
    public readonly CircuitIndex Index = index;
    public readonly int N = n;
}
