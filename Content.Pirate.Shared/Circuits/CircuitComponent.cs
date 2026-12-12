// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Pirate.Shared.Circuits;

/// <summary>
/// A programmable board. Only the console's users receive its program.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CircuitComponent : Component
{
    public const int PortsCount = 8;
    public const int MaxGates = 256;

    [DataField(serverOnly: true)]
    public CircuitData Data = new();

    public EntityUid? Housing;
    public readonly CircuitValue[] Inputs = new CircuitValue[PortsCount];
    public readonly Dictionary<CircuitIndex, List<int>> Dependents = new();
    public readonly HashSet<int> Changed = new();

    public CircuitValue GetValue(CircuitIndex index)
    {
        if (index.GateIndex is { } gate)
            return Data.Gates[gate].Output;
        return index.PortIndex is { } port ? Inputs[port] : default;
    }

    public float GetFloat(CircuitIndex index) => GetValue(index).Number;
    public bool GetBool(CircuitIndex index) => GetFloat(index) != 0;
    public int GetInt(CircuitIndex index) => (int) Math.Floor(GetFloat(index) + 0.5f);
    public string GetString(CircuitIndex index) => GetValue(index).ToString();

    /// <summary>Rebuild reverse links only when installing a program.</summary>
    public void Prepare()
    {
        Array.Clear(Inputs);
        Changed.Clear();
        Dependents.Clear();
        for (var i = 0; i < Data.Gates.Count; i++)
        {
            Changed.Add(i);
            foreach (var input in Data.Gates[i].Inputs)
            {
                if (!input.Valid)
                    continue;
                if (!Dependents.TryGetValue(input, out var gates))
                    Dependents[input] = gates = new List<int>();
                gates.Add(i);
            }
        }
    }

    public void Schedule(CircuitIndex input)
    {
        if (Dependents.TryGetValue(input, out var gates))
            Changed.UnionWith(gates);
    }
}

[DataDefinition, Serializable, NetSerializable]
public sealed partial class CircuitData
{
    [DataField]
    public List<CircuitIndex> OutputIndices = new(new CircuitIndex[CircuitComponent.PortsCount]);

    [DataField]
    public List<CircuitGate> Gates = new();

    public bool ValidIndex(CircuitIndex index)
        => index.Raw != 0 && index.Raw >= -CircuitComponent.PortsCount && index.Raw <= Gates.Count;

    public bool Validate()
    {
        if (Gates == null || Gates.Count > CircuitComponent.MaxGates ||
            OutputIndices == null || OutputIndices.Count != CircuitComponent.PortsCount)
            return false;

        foreach (var gate in Gates)
        {
            if (gate == null || !gate.Validate() || !ConnectionsValid(gate.Inputs))
                return false;
        }

        return ConnectionsValid(OutputIndices);
    }

    private bool ConnectionsValid(List<CircuitIndex> inputs)
    {
        foreach (var index in inputs)
        {
            if (index.Valid && !ValidIndex(index))
                return false;
        }

        return true;
    }

    public bool Link(CircuitIndex input, CircuitIndex target, int pin)
    {
        if (!ValidIndex(target) || input.Valid && !ValidIndex(input))
            return false;

        if (target.GateIndex is { } index)
        {
            var inputs = Gates[index].Inputs;
            if (pin < 0 || pin >= inputs.Count)
                return false;

            inputs[pin] = input;
            return true;
        }

        if (target.PortIndex is not { } port || pin != 0)
            return false;

        OutputIndices[port] = input;
        return true;
    }

    public void RemoveGate(int index)
    {
        Gates.RemoveAt(index);
        foreach (var gate in Gates)
            Reindex(gate.Inputs);
        Reindex(OutputIndices);

        void Reindex(List<CircuitIndex> inputs)
        {
            for (var i = 0; i < inputs.Count; i++)
            {
                if (inputs[i].GateIndex is not { } gate || gate < index)
                    continue;
                inputs[i] = gate == index ? CircuitIndex.Invalid : CircuitIndex.Gate(gate - 1);
            }
        }
    }
}
