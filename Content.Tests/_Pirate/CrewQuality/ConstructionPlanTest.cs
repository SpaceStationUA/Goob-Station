// SPDX-License-Identifier: AGPL-3.0-or-later

using System.IO;
using System.Numerics;
using Content.Client.Construction;
using NUnit.Framework;
using Robust.Shared.Maths;

namespace Content.Tests._Pirate.CrewQuality;

[TestFixture]
public sealed class ConstructionPlanTest
{
    [Test]
    public void PlanRoundTripPreservesLayoutAndNote()
    {
        var plan = new ConstructionPlan { Note = "Вхід зліва #1" };
        plan.Entries.Add(new("Window", Vector2.Zero, Direction.South));
        plan.Entries.Add(new("Grille", new(-1.5f, 3.25f), Direction.West));
        using var writer = new StringWriter();
        plan.Write(writer);
        using var reader = new StringReader(writer.ToString());
        var read = ConstructionPlan.Read(reader);
        Assert.That(read.Note, Is.EqualTo(plan.Note));
        Assert.That(read.Entries, Is.EqualTo(plan.Entries));
    }

    [TestCase("0,NaN", "East")]
    [TestCase("800,0", "North")]
    [TestCase("0,1", "NorthEast")]
    [TestCase("0,1", "invalid")]
    [TestCase("1", "South")]
    public void RejectInvalidPlacement(string offset, string direction)
    {
        using var reader = new StringReader($"version: 1\nentries:\n- recipe: Grille\n  offset: '{offset}'\n  direction: {direction}");
        Assert.Throws<InvalidDataException>(() => ConstructionPlan.Read(reader));
    }
}
