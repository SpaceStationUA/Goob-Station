// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Numerics;
using Content.Pirate.Shared.Circuits;
using Content.Shared._Pirate.Screens;
using NUnit.Framework;

namespace Content.Tests._Pirate.Automation;

[TestFixture]
public sealed class StationAutomationTest
{
    [Test]
    public void ImportEnforcesBoardCapacityAndValidReferences()
    {
        var program = new CircuitData();
        for (var i = 0; i < CircuitComponent.MaxGates; i++)
            program.Gates.Add(new CircuitLogicGate());

        Assert.That(program.Validate(), Is.True);
        program.Gates.Add(new CircuitIfElse());
        Assert.That(program.Validate(), Is.False);
        program.Gates.RemoveAt(CircuitComponent.MaxGates);

        var last = CircuitIndex.Gate(CircuitComponent.MaxGates - 1);
        var port = CircuitIndex.Port(CircuitComponent.PortsCount - 1);
        Assert.That(program.Link(port, last, 1), Is.True);
        Assert.That(program.Link(last, port, 0), Is.True);
        Assert.That(program.Link(port, last, -1), Is.False);
        Assert.That(program.Link(last, CircuitIndex.Port(CircuitComponent.PortsCount), 0), Is.False);
        Assert.That(program.Link(CircuitIndex.Gate(CircuitComponent.MaxGates), port, 0), Is.False);

        program.Gates[0].Inputs[0] = new CircuitIndex(int.MinValue);
        Assert.That(program.Validate(), Is.False);
        program.Gates[0].Inputs[0] = port;
        program.Gates[0].Pos = new Vector2(float.NaN, 0);
        Assert.That(program.Validate(), Is.False);
        program.Gates[0].Pos = Vector2.Zero;
        program.OutputIndices.Add(CircuitIndex.Invalid);
        Assert.That(program.Validate(), Is.False);
    }

    [Test]
    public void DeletingGateRepairsFeedbackAndLeavesDirectPortsConnected()
    {
        var program = new CircuitData
        {
            Gates = [new CircuitIfElse(), new CircuitLogicGate(), new CircuitMathGate()],
        };
        Assert.That(program.Validate(), Is.True);
        var first = CircuitIndex.Gate(0);
        var second = CircuitIndex.Gate(1);
        var third = CircuitIndex.Gate(2);
        program.Link(second, first, 0);
        program.Link(third, first, 1);
        program.Link(third, third, 0);
        program.Link(third, CircuitIndex.Port(0), 0);
        program.Link(CircuitIndex.Port(2), CircuitIndex.Port(1), 0);
        program.RemoveGate(1);

        Assert.That(program.Validate(), Is.True);
        Assert.That(program.Gates[0].Inputs[0], Is.EqualTo(CircuitIndex.Invalid));
        Assert.That(program.Gates[0].Inputs[1], Is.EqualTo(second));
        Assert.That(program.Gates[1].Inputs[0], Is.EqualTo(second));
        Assert.That(program.OutputIndices[0], Is.EqualTo(second));
        Assert.That(program.OutputIndices[1], Is.EqualTo(CircuitIndex.Port(2)));
    }

    [Test]
    public void ConstantsMustFitTheNetworkAndFileFormat()
    {
        var gate = new CircuitConstantGate { Value = CircuitValue.From("Вільно") };
        Assert.That(gate.Validate(), Is.True);
        gate.Value = CircuitValue.From(new string('а', CircuitValue.MaxText + 1));
        Assert.That(gate.Validate(), Is.False);
        gate.Value = new CircuitValue(GateValue.Number, float.PositiveInfinity);
        Assert.That(gate.Validate(), Is.False);
        gate.Value = new CircuitValue(GateValue.Bool, 7);
        Assert.That(gate.Validate(), Is.False);
        Assert.That(CircuitValue.From(float.NaN).Number, Is.Zero);
    }

    [Test]
    public void CountdownOverridesAndThenRestoresTheSelectedContent()
    {
        var settings = new DisplaySettings(StatusDisplayContent.Text, true, "Медбей", "у каплиці");
        var now = TimeSpan.FromSeconds(10);
        Assert.That(settings.Valid(), Is.True);
        Assert.That(settings.GetContent(now, now + TimeSpan.FromSeconds(1)),
            Is.EqualTo(StatusDisplayContent.EstimatedTimeOfArrival));
        Assert.That(settings.GetContent(now, now), Is.EqualTo(StatusDisplayContent.Text));
        Assert.That(settings.GetContent(now, TimeSpan.Zero), Is.EqualTo(StatusDisplayContent.Text));
        Assert.That((settings with { Content = (StatusDisplayContent) 255 }).Valid(), Is.False);
        Assert.That((settings with { Line1 = "a\nb" }).Valid(), Is.False);
        Assert.That((settings with { Line2 = new string('я', DisplaySettings.LineLimit + 1) }).Valid(), Is.False);
    }
}
