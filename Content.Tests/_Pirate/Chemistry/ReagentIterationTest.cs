// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using NUnit.Framework;

namespace Content.Tests._Pirate.Chemistry;

[TestFixture]
public sealed class ReagentIterationTest
{
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(6)]
    public void DirectAndInterfaceEnumerationPreserveReagentOrder(int count)
    {
        var items = Enumerable.Range(1, count)
            .Select(i => new ReagentQuantity($"Reagent{i}", i)).ToArray();
        var solution = new Solution(items);
        var direct = new List<ReagentQuantity>();
        foreach (var item in solution)
            direct.Add(item);

        Assert.That(direct, Is.EqualTo(items));
        Assert.That(((IEnumerable<ReagentQuantity>) solution).ToArray(), Is.EqualTo(items));
        var untyped = new List<ReagentQuantity>();
        foreach (ReagentQuantity item in (IEnumerable) solution)
            untyped.Add(item);
        Assert.That(untyped, Is.EqualTo(items));
    }

    [Test]
    public void ConstructedIdsKeepSeparateListsAndCopyReagentData()
    {
        var original = new DnaData { DNA = "first" };
        var id = new ReagentId("Blood", [original]);
        original.DNA = "second";
        Assert.That(((DnaData) id.Data!.Single()).DNA, Is.EqualTo("first"));

        var first = new ReagentId();
        var second = new ReagentId("Water", null);
        Assert.That(first.Data, Is.Not.Null.And.Empty);
        Assert.That(second.Data, Is.Not.Null.And.Empty);
        Assert.That(second.Data, Is.Not.SameAs(first.Data));
    }
}
