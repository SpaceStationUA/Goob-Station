// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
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

        // Reset in the options tab, then change particles before pressing Apply.
        GraphicsQualityPresets.Apply(cfg, GraphicsQualityLevel.Ultra);
        cfg.SetCVar(PirateVars.GraphicsQualityAuto, true);
        cfg.SetCVar(CVars.LightResolutionScale, CVars.LightResolutionScale.DefaultValue);
        cfg.SetCVar(GoobCVars.ParticleQuality, 1);
        GraphicsQualityPresets.UseCurrentSettings(cfg);
        Assert.That(cfg.GetCVar(PirateVars.GraphicsQualityAuto), Is.False);
        Assert.That(cfg.GetCVar(PirateVars.GraphicsQuality), Is.EqualTo((int) GraphicsQualityLevel.Custom));
        Assert.That(cfg.GetCVar(CVars.LightResolutionScale), Is.EqualTo(CVars.LightResolutionScale.DefaultValue));
        Assert.That(cfg.GetCVar(GoobCVars.ParticleQuality), Is.EqualTo(1));
    }

    [TestCase(2, GraphicsQualityLevel.Medium)]
    [TestCase(8, GraphicsQualityLevel.High)]
    public void AutoKeepsDefaultLightingAndRespectsChosenPresets(int cores, GraphicsQualityLevel expected)
    {
        var cfg = MockInterfaces.MakeConfigurationManager(new Mock<IGameTiming>().Object, new LogManager(),
            isServer: false, loadCvarsFromTypes: [typeof(CVars), typeof(CCVars), typeof(GoobCVars), typeof(PirateVars)]);
        const GraphicsQualityLevel custom = GraphicsQualityLevel.Custom;
        var start = GraphicsQualityPresets.AutoStart(cfg, custom, cores);
        Assert.That(start, Is.EqualTo(expected));
        GraphicsQualityPresets.Apply(cfg, start);
        Assert.That(cfg.GetCVar(CVars.LightResolutionScale), Is.EqualTo(CVars.LightResolutionScale.DefaultValue));

        foreach (var level in Enum.GetValues<GraphicsQualityLevel>())
        {
            if (level == custom)
                continue;

            GraphicsQualityPresets.Apply(cfg, level);
            Assert.That(GraphicsQualityPresets.AutoStart(cfg, level, cores), Is.EqualTo(level));
        }

        foreach (var level in new[] { GraphicsQualityLevel.Low, GraphicsQualityLevel.Medium })
        {
            GraphicsQualityPresets.Apply(cfg, level);
            cfg.SetCVar(PirateVars.GraphicsQuality, (int) custom);
            Assert.That(GraphicsQualityPresets.AutoStart(cfg, custom, cores), Is.EqualTo(level));
        }
    }

    [TestCase(false, 30, 29.9f, false)]
    [TestCase(false, 30, 25f, true)]
    [TestCase(false, 40, 39.9f, false)]
    [TestCase(false, 60, 39.9f, true)]
    [TestCase(false, 0, 30f, true)]
    [TestCase(true, 30, 30f, true)]
    public void OnlyAnActiveFrameCapLimitsTheTarget(bool vsync, int cap, float fps, bool stepDown)
    {
        var controller = new AdaptiveQuality();
        var target = AdaptiveQuality.TargetFps(40, vsync, cap);
        const GraphicsQualityLevel high = GraphicsQualityLevel.High;
        Assert.That(controller.Measure(high, fps, target), Is.EqualTo(high));
        Assert.That(controller.Measure(high, fps, target), Is.EqualTo(high));
        Assert.That(controller.Measure(high, fps, target), Is.EqualTo(stepDown ? GraphicsQualityLevel.Medium : high));
    }

    [TestCase(40f)]
    [TestCase(41f)]
    public void ReachingTargetRetainsStepEvenWithSmallGain(float fps)
    {
        var controller = new AdaptiveQuality();
        const GraphicsQualityLevel high = GraphicsQualityLevel.High;
        const GraphicsQualityLevel medium = GraphicsQualityLevel.Medium;
        controller.Measure(high, 38, 40);
        controller.Measure(high, 38, 40);
        Assert.That(controller.Measure(high, 38, 40), Is.EqualTo(medium));
        Assert.That(controller.Measure(medium, fps, 40), Is.EqualTo(medium));
        Assert.That(controller.Stopped, Is.False);
    }

    [TestCase(32f, GraphicsQualityLevel.High, true)]
    [TestCase(33f, GraphicsQualityLevel.Medium, false)]
    [TestCase(60f, GraphicsQualityLevel.Medium, false)]
    public void RetainStepWithTenPercentGainOrTargetReached(float fps, GraphicsQualityLevel expected, bool stopped)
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
