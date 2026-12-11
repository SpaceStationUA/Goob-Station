// SPDX-License-Identifier: AGPL-3.0-only

using System;
using System.Linq;
using Content.Server._Pirate.Paint;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using static Content.Shared._Pirate.Paint.PaintSessionAction;

namespace Content.Tests._Pirate.Paint;

[TestFixture]
public sealed class CollaborativeCanvasTest
{
    private static readonly NetEntity Host = new(1);
    private static readonly NetEntity Guest = new(2);

    private static CollaborativeCanvas OpenCanvas()
    {
        var canvas = new CollaborativeCanvas(Host, "Ian", Color.White, new Color[2]);
        canvas.Open(Guest, "Lisa");
        return canvas;
    }

    [Test]
    public void OnlyTheInvitedArtistCanAcceptAndOnlyTheHostCanAdmitApplicants()
    {
        var canvas = OpenCanvas();
        var viewer = new NetEntity(3);
        canvas.Open(viewer, "Runtime");
        Assert.That(canvas.Apply(Host, new(Invite, Guest), default, out _), Is.True);
        Assert.That(canvas.Apply(viewer, new(Accept, Guest), default, out _), Is.False);
        Assert.That(canvas.Stroke(Guest, 1, Color.Black, [0]), Is.Zero);
        Assert.That(canvas.Apply(Guest, new(Accept), default, out _), Is.True);
        Assert.That(canvas.Apply(viewer, new(Request), default, out _), Is.True);
        Assert.That(canvas.Apply(Guest, new(Accept, viewer), default, out _), Is.False);
        Assert.That(canvas.Apply(Host, new(Accept, viewer), default, out _), Is.True);
        Assert.That(canvas.Apply(Host, new(Remove, Guest), default, out _), Is.True);
        Assert.That(canvas.Stroke(Guest, 2, Color.Black, [0]), Is.Zero);
        Assert.That(canvas.Apply(Guest, new(Request), default, out _), Is.False);
        var later = TimeSpan.FromSeconds(61);
        canvas.Expire(later);
        Assert.That(canvas.Apply(Guest, new(Request), later, out _), Is.True);
    }

    [Test]
    public void ErasingAndUndoRevealOtherArtistsAndNeverOverwriteTheirPixels()
    {
        var canvas = OpenCanvas();
        Assert.That(canvas.Stroke(Host, 1, Color.Red, [0]), Is.EqualTo(1));
        Assert.That(canvas.Apply(Guest, new(Request), default, out _), Is.True);
        Assert.That(canvas.Apply(Host, new(Accept, Guest), default, out _), Is.True);
        Assert.That(canvas.Apply(Guest, new(Select, layer: 1), default, out _), Is.False);
        Assert.That(canvas.Apply(Guest, new(Delete, layer: 1), default, out _), Is.False);
        Assert.That(canvas.Stroke(Guest, 1, Color.Blue, [0]), Is.EqualTo(1));
        Assert.That(canvas.Composite(0), Is.EqualTo(Color.Blue));
        Assert.That(canvas.Apply(Guest, new(Opacity, layer: 2, opacity: 50), default, out var redraw), Is.True);
        Assert.That(redraw, Is.True);
        Assert.That(canvas.Composite(0), Is.EqualTo(Color.InterpolateBetween(Color.Red, Color.Blue, 0.5f)));

        Assert.That(canvas.Apply(Guest, new(Lower, layer: 2), default, out _), Is.True);
        Assert.That(canvas.Composite(0), Is.EqualTo(Color.Red));
        Assert.That(canvas.Apply(Host, new(Toggle, layer: 1), default, out _), Is.True);
        Assert.That(canvas.Composite(0), Is.EqualTo(Color.InterpolateBetween(Color.White, Color.Blue, 0.5f)));
        Assert.That(canvas.Stroke(Guest, 2, default, [0]), Is.EqualTo(1));
        Assert.That(canvas.Composite(0), Is.EqualTo(Color.White));
        Assert.That(canvas.Undo(Guest, []), Is.True);
        Assert.That(canvas.Apply(Host, new(Toggle, layer: 1), default, out _), Is.True);
        Assert.That(canvas.Composite(0), Is.EqualTo(Color.Red));
        Assert.That(canvas.Artists(), Is.EqualTo("Ian, Lisa"));
    }

    [Test]
    public void ExpiredInvitationsAndAbsentHostsDoNotLeaveAnUneditableCanvas()
    {
        var canvas = OpenCanvas();
        Assert.That(canvas.Apply(Host, new(Invite, Guest), default, out _), Is.True);
        var later = TimeSpan.FromMinutes(1);
        Assert.That(canvas.Apply(Guest, new(Accept), later, out _), Is.False);
        canvas.Expire(later);
        Assert.That(canvas.Apply(Guest, new(Request), later, out _), Is.True);
        Assert.That(canvas.Apply(Host, new(Accept, Guest), later, out _), Is.True);
        canvas.Close(Host, later);
        canvas.Expire(later + TimeSpan.FromMinutes(5));
        Assert.That(canvas.Host, Is.EqualTo(Guest));
        canvas.Close(Guest, later + TimeSpan.FromMinutes(5));
        canvas.Expire(later + TimeSpan.FromMinutes(10));
        Assert.That(canvas.Host.Valid, Is.False);
    }

    [Test]
    public void HostCanDeleteArtworkAfterAnArtistLeavesAndClosesTheWindow()
    {
        var canvas = OpenCanvas();
        canvas.Apply(Host, new(Invite, Guest), default, out _);
        canvas.Apply(Guest, new(Accept), default, out _);
        canvas.Stroke(Guest, 1, Color.Red, [0]);
        Assert.That(canvas.Apply(Guest, new(Leave), default, out _), Is.True);
        canvas.Close(Guest, default);
        Assert.That(canvas.Composite(0), Is.EqualTo(Color.Red));
        Assert.That(canvas.Apply(Host, new(Delete, layer: 2), default, out var redraw), Is.True);
        Assert.That(redraw, Is.True);
        Assert.That(canvas.Composite(0), Is.EqualTo(Color.White));
    }

    [Test]
    public void LayerAndEditorLimitsApplyOnTheServer()
    {
        var canvas = OpenCanvas();
        foreach (var id in Enumerable.Range(1, 4))
        {
            var artist = new NetEntity(id);
            if (artist != Host)
            {
                canvas.Open(artist, "Guest");
                Assert.That(canvas.Apply(Host, new(Invite, artist), default, out _), Is.True);
                Assert.That(canvas.Apply(artist, new(Accept), default, out _), Is.True);
            }

            for (var layer = 1; layer < 8; layer++)
                Assert.That(canvas.Apply(artist, new(Create), default, out _), Is.True);
            Assert.That(canvas.Apply(artist, new(Create), default, out _), Is.False);
        }

        var extra = new NetEntity(5);
        canvas.Open(extra, "Extra");
        Assert.That(canvas.Apply(extra, new(Request), default, out _), Is.False);
        Assert.That(canvas.Apply(Guest, new(Leave), default, out _), Is.True);
        Assert.That(canvas.Apply(extra, new(Request), default, out _), Is.False);
        Assert.That(canvas.Apply(Host, new(Invite, extra), default, out _), Is.False);
        Assert.That(canvas.Apply(Guest, new(Request), default, out _), Is.True);
        Assert.That(canvas.Apply(Host, new(Accept, Guest), default, out _), Is.True);
        Assert.That(canvas.State().Layers, Has.Length.EqualTo(32));
    }
}
