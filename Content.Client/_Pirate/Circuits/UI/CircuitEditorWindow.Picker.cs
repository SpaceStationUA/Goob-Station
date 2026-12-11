// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Pirate.Shared.Circuits;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Reflection;
using Robust.Shared.Sandboxing;
using Robust.Shared.Utility;

namespace Content.Client._Pirate.Circuits.UI;

public sealed partial class CircuitEditorWindow
{
    [Dependency] private readonly IReflectionManager _reflection = default!;
    [Dependency] private readonly ISandboxHelper _sandbox = default!;

    private GatePickerWindow? _constWindow;

    private void SetupPicker()
    {
        OnClose += () => _constWindow?.Close();

        var types = _reflection.GetAllChildren<CircuitGate>();
        var gates = new Dictionary<string, List<CircuitGate>>();
        foreach (var type in types)
        {
            var gate = (CircuitGate) _sandbox.CreateInstance(type);
            var cat = gate.Category;
            if (cat == string.Empty)
                continue; // ignore hidden ones

            var list = gates.GetOrNew(cat);
            gate.AddVariants(list);
        }

        NewGatesContainer.AddChild(new Label()
        {
            Text = Loc.GetString("circuit-category-constants")
        });
        AddConstButton<BoolPickerWindow>(Loc.GetString("circuit-editor-bool"));
        AddConstButton<NumberPickerWindow>(Loc.GetString("circuit-editor-number"));
        AddConstButton<StringPickerWindow>(Loc.GetString("circuit-editor-string"));

        foreach (var (cat, list) in gates)
        {
            NewGatesContainer.AddChild(new Label()
            {
                Text = cat
            });

            foreach (var gate in list)
            {
                var button = new Button { Text = gate.Name };
                button.OnPressed += _ => AddGate(gate);
                CircuitGateControl.AddTooltip(button, gate);
                NewGatesContainer.AddChild(button);
            }
        }
    }

    private void AddGate(CircuitGate gate)
    {
        if (!HasCircuit)
            return;

        gate.Pos = GatesScroll.GetScrollValue() + GatesScroll.Size * 0.5f - Center;
        OnAddGate?.Invoke(gate);
    }

    private void AddConstButton<T>(string name) where T : GatePickerWindow, new()
    {
        var button = new Button();
        button.Text = name;
        button.OnPressed += _ =>
        {
            _constWindow?.Close();
            // Generic construction uses Activator, which the client sandbox forbids.
            _constWindow = (T) _sandbox.CreateInstance(typeof(T));
            _constWindow.OpenCentered();
            _constWindow.OnPicked += AddGate;
            _constWindow.OnClose += () =>
            {
                _constWindow = null;
            };
        };
        NewGatesContainer.AddChild(button);
    }
}
