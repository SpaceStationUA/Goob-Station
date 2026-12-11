// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Pirate.ParadoxClone;
using Content.Shared._Pirate.ParadoxClone;
using NUnit.Framework;

namespace Content.Tests._Pirate.ParadoxClone;

[TestFixture]
public sealed class ParadoxOriginalsTest
{
    private static readonly ParadoxOriginal Anna = new(new(1), new(2), "anna");
    private static readonly ParadoxOriginal Zed = new(new(3), new(4), "Zed");

    [Test]
    public void CannotChooseBeforeOriginalsAreOffered()
    {
        var originals = new ParadoxOriginals();
        Assert.That(originals.State.Names, Is.Null);
        Assert.That(originals.TryGet(new ChooseParadoxOriginal(0, originals.State.Revision), out _), Is.False);
    }

    [Test]
    public void IndicesMatchTheDisplayedOrder()
    {
        var originals = new ParadoxOriginals();
        originals.Set([Zed, Anna]);
        var state = originals.State;

        Assert.That(state.Names, Is.EqualTo(new[] { Anna.Name, Zed.Name }));
        Assert.That(originals.TryGet(new ChooseParadoxOriginal(0, state.Revision), out var first), Is.True);
        Assert.That(originals.TryGet(new ChooseParadoxOriginal(1, state.Revision), out var last), Is.True);
        Assert.That(first, Is.EqualTo(Anna));
        Assert.That(last, Is.EqualTo(Zed));
    }

    [Test]
    public void IdenticalNamesKeepDistinctMindsAndBodies()
    {
        var originals = new ParadoxOriginals();
        var other = Zed with { Name = Anna.Name };
        originals.Set([Anna, other]);
        var state = originals.State;

        Assert.That(state.Names, Is.EqualTo(new[] { "anna", "anna (2)" }));
        Assert.That(originals.TryGet(new ChooseParadoxOriginal(0, state.Revision), out var first), Is.True);
        Assert.That(originals.TryGet(new ChooseParadoxOriginal(1, state.Revision), out var second), Is.True);
        Assert.That(new[] { first, second }, Is.EquivalentTo(new[] { Anna, other }));
    }

    [Test]
    public void NumberedLabelsLeaveExistingNamesIntact()
    {
        var originals = new ParadoxOriginals();
        var numbered = new ParadoxOriginal(new(5), new(6), "anna (2)");
        originals.Set([Anna, Zed with { Name = Anna.Name }, numbered]);
        var state = originals.State;

        Assert.That(state.Names, Is.EqualTo(new[] { "anna", "anna (3)", "anna (2)" }));
        Assert.That(originals.TryGet(new ChooseParadoxOriginal(2, state.Revision), out var selected), Is.True);
        Assert.That(selected, Is.EqualTo(numbered));
    }

    [Test]
    public void RefreshRejectsAnOldChoiceEvenWhenTheIndexIsReused()
    {
        var originals = new ParadoxOriginals();
        originals.Set([Anna]);
        var previous = new ChooseParadoxOriginal(0, originals.State.Revision);
        originals.Set([Zed]);

        Assert.That(originals.TryGet(previous, out _), Is.False);
        Assert.That(originals.TryGet(new ChooseParadoxOriginal(0, originals.State.Revision), out var current), Is.True);
        Assert.That(current, Is.EqualTo(Zed));
    }

    [TestCase(-1, 0)]
    [TestCase(2, 0)]
    [TestCase(int.MaxValue, 0)]
    [TestCase(0, 1)]
    public void InvalidIndexOrRevisionCannotSelectAnOriginal(int index, int revisionOffset)
    {
        var originals = new ParadoxOriginals();
        originals.Set([Anna, Zed]);
        var choice = new ChooseParadoxOriginal(index, originals.State.Revision + revisionOffset);
        Assert.That(originals.TryGet(choice, out _), Is.False);
    }
}
