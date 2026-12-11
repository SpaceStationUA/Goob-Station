// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Pirate.Shared.Circuits;
using Content.Server.DeviceLinking.Systems;
using Content.Shared.DeviceLinking;
using Content.Shared.DeviceLinking.Events;
using Content.Shared.DeviceNetwork;
using Content.Shared.Power;
using Content.Shared.Power.EntitySystems;
using Content.Shared.PowerCell;
using Content.Shared.PowerCell.Components;
using Robust.Shared.Containers;

namespace Content.Server._Pirate.Circuits;

[RegisterComponent]
public sealed partial class CircuitHousingComponent : Component
{
    [DataField] public string SlotId = "circuit";
    public EntityUid? Circuit;
    public bool Powered;
    internal readonly (EntityUid? Source, CircuitValue Value)[] Levels =
        new (EntityUid?, CircuitValue)[CircuitComponent.PortsCount];
}

/// <summary>
/// Runs installed boards. Each gate runs at most once per tick, even with feedback.
/// </summary>
public sealed class CircuitHousingSystem : EntitySystem
{
    [Dependency] private readonly PowerCellSystem _cell = default!;
    [Dependency] private readonly SharedPowerReceiverSystem _power = default!;
    [Dependency] private readonly DeviceLinkSystem _device = default!;

    private readonly List<int> _changed = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CircuitHousingComponent, EntInsertedIntoContainerMessage>(OnCircuitInserted);
        SubscribeLocalEvent<CircuitHousingComponent, EntRemovedFromContainerMessage>(OnCircuitRemoved);
        SubscribeLocalEvent<CircuitHousingComponent, PowerChangedEvent>(OnPowerChanged);
        SubscribeLocalEvent<CircuitHousingComponent, PowerCellSlotEmptyEvent>(OnCellEmpty);
        SubscribeLocalEvent<CircuitHousingComponent, PowerCellChangedEvent>(OnCellChanged);
        SubscribeLocalEvent<CircuitHousingComponent, SignalReceivedEvent>(OnSignal);
        SubscribeLocalEvent<CircuitHousingComponent, NewLinkEvent>(OnLink);
    }

    private void OnCircuitInserted(Entity<CircuitHousingComponent> ent, ref EntInsertedIntoContainerMessage args)
    {
        if (args.Container.ID != ent.Comp.SlotId || !TryComp<CircuitComponent>(args.Entity, out var circuit))
            return;

        circuit.Housing = ent.Owner;
        ent.Comp.Circuit = args.Entity;
        if (HasComp<PowerCellDrawComponent>(ent))
        {
            _cell.SetDrawEnabled(ent.Owner, true);
            ent.Comp.Powered = _cell.HasDrawCharge(ent.Owner);
        }
        else
        {
            _power.SetPowerDisabled(ent.Owner, false);
        }

        if (ent.Comp.Powered)
            Start(ent, circuit);
    }

    private void OnCircuitRemoved(Entity<CircuitHousingComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID != ent.Comp.SlotId || ent.Comp.Circuit != args.Entity)
            return;

        ent.Comp.Circuit = null;
        if (TryComp<CircuitComponent>(args.Entity, out var circuit))
        {
            circuit.Housing = null;
            if (ent.Comp.Powered && !TerminatingOrDeleted(ent.Owner))
                ClearOutputs(ent.Owner, circuit);
        }

        if (HasComp<PowerCellDrawComponent>(ent))
            _cell.SetDrawEnabled(ent.Owner, false);
        else
            _power.SetPowerDisabled(ent.Owner, true);
    }

    private void OnPowerChanged(Entity<CircuitHousingComponent> ent, ref PowerChangedEvent args)
        => SetPowered(ent, args.Powered);

    private void OnCellEmpty(Entity<CircuitHousingComponent> ent, ref PowerCellSlotEmptyEvent args)
        => SetPowered(ent, false);

    private void OnCellChanged(Entity<CircuitHousingComponent> ent, ref PowerCellChangedEvent args)
        => SetPowered(ent, _cell.HasDrawCharge(ent.Owner));

    private void SetPowered(Entity<CircuitHousingComponent> ent, bool powered)
    {
        if (ent.Comp.Powered == powered)
            return;

        ent.Comp.Powered = powered;
        if (!TryComp<CircuitComponent>(ent.Comp.Circuit, out var circuit))
            return;

        if (powered)
            Start(ent, circuit);
        else
            ClearOutputs(ent.Owner, circuit);
    }

    private void Start(Entity<CircuitHousingComponent> ent, CircuitComponent circuit)
    {
        circuit.Prepare();
        // Levels belong to the housing. Restore only signals from still-connected sources.
        for (var i = 0; i < circuit.Inputs.Length; i++)
        {
            var (source, value) = ent.Comp.Levels[i];
            if (source is not { } uid || !HasComp<DeviceLinkSourceComponent>(uid))
                continue;

            var port = $"Circuit{i + 1}";
            if (_device.GetLinks(uid, ent.Owner).Any(link => link.sink.Id == port))
                circuit.Inputs[i] = value;
        }

        // Evaluate inputs before consumers, including boards built in reverse order.
        // Sending intermediate outputs can leave rate-limited screens stuck on false.
        var visited = new bool[circuit.Data.Gates.Count];
        for (var i = 0; i < visited.Length; i++)
            Evaluate(i);

        void Evaluate(int index)
        {
            if (visited[index])
                return;

            visited[index] = true;
            var gate = circuit.Data.Gates[index];
            foreach (var input in gate.Inputs)
            {
                if (input.GateIndex is { } upstream)
                    Evaluate(upstream);
            }

            circuit.Changed.Remove(index);
            var old = gate.Output;
            gate.Update(circuit);
            if (old != gate.Output)
                circuit.Schedule(CircuitIndex.Gate(index));
        }

        for (var i = 0; i < CircuitComponent.PortsCount; i++)
        {
            var index = circuit.Data.OutputIndices[i];
            if (index.Valid)
                SendOutput(circuit.Housing, i, circuit.GetValue(index));
        }
    }

    private void ClearOutputs(EntityUid housing, CircuitComponent circuit)
    {
        for (var i = 0; i < CircuitComponent.PortsCount; i++)
        {
            if (circuit.Data.OutputIndices[i].Valid)
                SendOutput(housing, i, default);
        }
    }

    private static bool TryPort(string port, out int index)
    {
        index = -1;
        if (!port.StartsWith("Circuit", StringComparison.Ordinal) || !int.TryParse(port[7..], out var id) ||
            id < 1 || id > CircuitComponent.PortsCount)
            return false;

        index = id - 1;
        return true;
    }

    private void OnLink(Entity<CircuitHousingComponent> ent, ref NewLinkEvent args)
    {
        if (args.Source != ent.Owner || !ent.Comp.Powered || !TryPort(args.SourcePort, out var port) ||
            !TryComp<CircuitComponent>(ent.Comp.Circuit, out var circuit))
            return;

        var output = circuit.Data.OutputIndices[port];
        if (output.Valid)
            _device.InvokeNewLink(args, OutputPayload(circuit.GetValue(output)));
    }

    private void OnSignal(Entity<CircuitHousingComponent> ent, ref SignalReceivedEvent args)
    {
        if (!TryPort(args.Port, out var port))
            return;

        var value = CircuitValue.Pulse;
        if (args.Data is { } data)
        {
            if (data.TryGetValue<float>("logic_number", out var number))
                value = CircuitValue.From(number);
            else if (data.TryGetValue<int>("logic_int", out var integer))
                value = CircuitValue.From(integer);
            else if (data.TryGetValue<string>("logic_string", out var text))
                value = CircuitValue.From(text.Length > CircuitValue.MaxText ? text[..CircuitValue.MaxText] : text);
            else if (data.TryGetValue<SignalState>(DeviceNetworkConstants.LogicState, out var signal) &&
                     signal != SignalState.Momentary)
                value = CircuitValue.From(signal == SignalState.High);
        }

        // Remember changes while the board or its battery is removed. Never replay pulses.
        ent.Comp.Levels[port] = value == CircuitValue.Pulse ? default : (args.Trigger, value);
        if (!ent.Comp.Powered || !TryComp<CircuitComponent>(ent.Comp.Circuit, out var circuit) ||
            circuit.Inputs[port] == value)
            return;

        circuit.Inputs[port] = value;
        Propagate(circuit, CircuitIndex.Port(port), value);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<CircuitHousingComponent>();
        while (query.MoveNext(out var housing))
        {
            if (!housing.Powered || !TryComp<CircuitComponent>(housing.Circuit, out var circuit))
                continue;

            if (circuit.Changed.Count != 0)
            {
                _changed.Clear();
                _changed.AddRange(circuit.Changed);
                circuit.Changed.Clear();
                foreach (var index in _changed)
                {
                    var gate = circuit.Data.Gates[index];
                    var old = gate.Output;
                    gate.Update(circuit);
                    if (gate.Output != old)
                        Propagate(circuit, CircuitIndex.Gate(index), gate.Output);
                }
            }

            for (var i = 0; i < circuit.Inputs.Length; i++)
            {
                if (circuit.Inputs[i] != CircuitValue.Pulse)
                    continue;

                circuit.Inputs[i] = default;
                Propagate(circuit, CircuitIndex.Port(i), default);
            }
        }
    }

    private void Propagate(CircuitComponent circuit, CircuitIndex input, CircuitValue value)
    {
        circuit.Schedule(input);
        for (var i = 0; i < CircuitComponent.PortsCount; i++)
        {
            if (circuit.Data.OutputIndices[i] == input)
                SendOutput(circuit.Housing, i, value);
        }
    }

    private void SendOutput(EntityUid? housing, int index, CircuitValue value)
    {
        if (housing is { } uid)
            _device.InvokePort(uid, $"Circuit{index + 1}", OutputPayload(value));
    }

    private static NetworkPayload OutputPayload(CircuitValue value)
    {
        // Pirate: signal screens understand integer/text payloads. Keep the original
        // float alongside them so a second board can use the exact value.
        var data = new NetworkPayload();
        switch (value.Kind)
        {
            case GateValue.Number:
                data["logic_number"] = value.Number;
                if (value.Number == (int) value.Number)
                    data["logic_int"] = (int) value.Number;
                else
                    data["logic_string"] = value.ToString();
                break;
            case GateValue.String:
                data["logic_string"] = value.Text;
                break;
            case GateValue.Any:
                data[DeviceNetworkConstants.LogicState] = SignalState.Momentary;
                break;
            default:
                data[DeviceNetworkConstants.LogicState] = value.Number == 0 ? SignalState.Low : SignalState.High;
                break;
        }

        return data;
    }
}
