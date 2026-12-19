// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client._Pirate.Graphics;
using Content.Shared._Pirate.CCVars;
using NUnit.Framework;

namespace Content.Tests._Pirate.Graphics;

[TestFixture]
public sealed class AdaptiveQualityTest
{
    [TestCase(32f, GraphicsQualityLevel.High, true)]
    [TestCase(33f, GraphicsQualityLevel.Medium, false)]
    [TestCase(60f, GraphicsQualityLevel.Medium, false)]
    public void StepIsRetainedOnlyWithTenPercentGain(float fps, GraphicsQualityLevel expected, bool stopped)
    {
        var controller = new AdaptiveQuality();
        const GraphicsQualityLevel high = GraphicsQualityLevel.High;
        foreach (var sample in new[] {30, 30, 40, 30, 30})
            Assert.That(controller.Measure(high, sample, 40), Is.EqualTo(high));

        var step = controller.Measure(high, 30, 40);
        Assert.That(step, Is.EqualTo(GraphicsQualityLevel.Medium));
        Assert.That(controller.Measure(step, fps, 40), Is.EqualTo(expected));
        Assert.That(controller.Stopped, Is.EqualTo(stopped));
        if (stopped)
        {
            for (var i = 0; i < 5; i++)
                Assert.That(controller.Measure(high, 10, 40), Is.EqualTo(high));
        }

        controller.Reset();
        Assert.That(controller.Stopped, Is.False);
        Assert.That(controller.Measure(high, 10, 40), Is.EqualTo(high));
    }

    [TestCase(GraphicsQualityLevel.Low)]
    [TestCase(GraphicsQualityLevel.Custom)]
    public void NeverLowerCustomOrMinimumPreset(GraphicsQualityLevel level)
    {
        var controller = new AdaptiveQuality();
        for (var i = 0; i < 6; i++)
            Assert.That(controller.Measure(level, 10, 40), Is.EqualTo(level));
    }
}
