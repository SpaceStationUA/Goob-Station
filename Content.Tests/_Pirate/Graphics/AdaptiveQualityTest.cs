// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client._Pirate.Graphics;
using Content.Shared._Pirate.CCVars;
using Content.Goobstation.Common.CCVar;
using Content.Shared.CCVar;
using Moq;
using NUnit.Framework;
using Robust.Shared;
using Robust.Shared.Log;
using Robust.Shared.Timing;
using Robust.UnitTesting;

namespace Content.Tests._Pirate.Graphics;

[TestFixture]
public sealed class AdaptiveQualityTest
{
    [Test]
    public void SwitchingPresetsRestoresTheLastManualProfile()
    {
        var cfg = MockInterfaces.MakeConfigurationManager(new Mock<IGameTiming>().Object, new LogManager(),
            isServer: false, loadCvarsFromTypes: [typeof(CVars), typeof(CCVars), typeof(GoobCVars), typeof(PirateVars)]);
        cfg.SetCVar(CVars.LightResolutionScale, 0.75f);
        cfg.SetCVar(CVars.LightBlur, false);
        cfg.SetCVar(GoobCVars.ParticleQuality, 2);

        GraphicsQualityPresets.Apply(cfg, GraphicsQualityLevel.Ultra);
        Assert.That(GraphicsQualityPresets.Matches(cfg, GraphicsQualityLevel.Ultra), Is.True);
        GraphicsQualityPresets.Apply(cfg, GraphicsQualityLevel.Low);
        Assert.That(GraphicsQualityPresets.Matches(cfg, GraphicsQualityLevel.Low), Is.True);
        GraphicsQualityPresets.Apply(cfg, GraphicsQualityLevel.Custom);

        Assert.That(cfg.GetCVar(CVars.LightResolutionScale), Is.EqualTo(0.75f));
        Assert.That(cfg.GetCVar(CVars.LightBlur), Is.False);
        Assert.That(cfg.GetCVar(GoobCVars.ParticleQuality), Is.EqualTo(2));

        cfg.SetCVar(CVars.LightBlur, true);
        GraphicsQualityPresets.Apply(cfg, GraphicsQualityLevel.Medium);
        GraphicsQualityPresets.Apply(cfg, GraphicsQualityLevel.Custom);
        Assert.That(cfg.GetCVar(CVars.LightBlur), Is.True);

        GraphicsQualityPresets.Apply(cfg, GraphicsQualityLevel.High);
        GraphicsQualityPresets.Apply(cfg, GraphicsQualityLevel.Custom, reset: true);
        Assert.That(cfg.GetCVar(CVars.LightResolutionScale), Is.EqualTo(CVars.LightResolutionScale.DefaultValue));
    }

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
