// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Numerics;
using Content.Shared._Pirate.Computers.TacticalPlanning;
using NUnit.Framework;
using Robust.Shared.Maths;

namespace Content.Tests._Pirate.Computers;

[TestFixture]
public sealed class TacticalPlanTest
{
    [Test]
    public void OnlyWellFormedAnnotationsAreAccepted()
    {
        static bool Valid(TacticalPlanAnnotationKind kind, IReadOnlyList<Vector2> points,
            TacticalPlanIcon icon = TacticalPlanIcon.None)
            => TacticalPlanDrawingValidation.TryValidate(kind, points, Color.Red, out _, icon);

        Assert.That(Valid(TacticalPlanAnnotationKind.Stroke, [Vector2.Zero]), Is.False);
        Assert.That(Valid(TacticalPlanAnnotationKind.Stroke, new Vector2[256]), Is.True);
        Assert.That(Valid(TacticalPlanAnnotationKind.Stroke, new Vector2[257]), Is.False);
        Assert.That(Valid(TacticalPlanAnnotationKind.Dot, [new Vector2(float.NaN)]), Is.False);
        Assert.That(Valid(TacticalPlanAnnotationKind.Dot, [new Vector2(4097f)]), Is.False);
        Assert.That(Valid(TacticalPlanAnnotationKind.Icon, [Vector2.Zero]), Is.False);
        Assert.That(Valid(TacticalPlanAnnotationKind.Icon, [Vector2.Zero], (TacticalPlanIcon)255), Is.False);
        Assert.That(Valid(TacticalPlanAnnotationKind.Dot, [Vector2.Zero], TacticalPlanIcon.Nuke), Is.False);
        Assert.That(Valid(TacticalPlanAnnotationKind.Icon, [Vector2.Zero], TacticalPlanIcon.Nuke), Is.True);
        Assert.That(TacticalPlanDrawingValidation.TryValidate(TacticalPlanAnnotationKind.Dot, [Vector2.Zero],
            Color.Transparent, out var ink), Is.True);
        Assert.That(ink.A, Is.EqualTo(1f));
        Assert.That(ink.R, Is.GreaterThanOrEqualTo(0.35f));
    }
}
