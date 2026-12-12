// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client._Pirate.Circuits.UI;
using Content.IntegrationTests.Tests.Interaction;
using Content.Pirate.Shared.Circuits;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Input;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;

namespace Content.IntegrationTests.Tests._Pirate.Automation;

public sealed class CircuitEditorInteractionTest : InteractionTest
{
    [Test]
    public async Task InsertedBoardCanBeEditedBeforeAndAfterReopening()
    {
        var console = await SpawnTarget("ComputerCircuitEditor");
        EntityUid board = default;
        await Server.WaitAssertion(() =>
        {
            ToggleNeedPower();
            board = SEntMan.SpawnAtPosition("Circuit", SEntMan.GetCoordinates(PlayerCoords));
            Assert.That(Server.System<ItemSlotsSystem>().TryInsert(ToServer(console), "circuit", board, null), Is.True);
        });
        await RunTicks(15);

        await PressKey(EngineKeyFunctions.Use);
        await RunTicks(15);
        var window = GetWindow<CircuitEditorWindow>();
        Assert.That(window.HasCircuit, Is.True);
        var picker = window.FindControl<BoxContainer>("NewGatesContainer");
        await ClickControl(GetControlFromChildren<Button>(button => button.Text == "IF", picker));
        await RunTicks(10);
        await ToggleOutput(window);
        await Client.WaitPost(() => window.Close());
        await RunTicks(15);

        var data = SEntMan.GetComponent<CircuitComponent>(board).Data;
        Assert.That(data.Gates, Has.Count.EqualTo(1));
        Assert.That(data.OutputIndices[0], Is.EqualTo(CircuitIndex.Gate(0)));

        await PressKey(ContentKeyFunctions.ActivateItemInWorld);
        await RunTicks(15);
        var reopened = GetWindow<CircuitEditorWindow>();
        Assert.That(reopened.HasCircuit, Is.True);
        await ToggleOutput(reopened);
        Assert.That(data.OutputIndices[0], Is.EqualTo(CircuitIndex.Invalid));
    }

    private async Task ToggleOutput(CircuitEditorWindow window)
    {
        var gate = GetControlFromChildren<CircuitGateControl>(window.FindControl<LayoutContainer>("GatesContainer"));
        await ClickControl(gate.GetPin(0, true)!);
        await ClickControl(window.FindControl<BoxContainer>("OutputPortsContainer").Children[0]);
        await RunTicks(10);
    }
}
