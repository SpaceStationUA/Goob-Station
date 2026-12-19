// SPDX-FileCopyrightText: 2024-2026 Starlight contributors (Rinary1, #7701)
// SPDX-License-Identifier: MIT

using Content.Shared._Pirate.CCVars;
using Content.Shared.CCVar;
using Content.Goobstation.Common.CCVar;
using Robust.Shared;
using Robust.Shared.Configuration;

namespace Content.Client._Pirate.Graphics;

public static class GraphicsQualityPresets
{
    /// <summary>
    /// One option and its value in each preset, ordered as <see cref="GraphicsQualityLevel"/>.
    /// </summary>
    public interface IEntry
    {
        void Apply(IConfigurationManager cfg, GraphicsQualityLevel level);
        bool Matches(IConfigurationManager cfg, GraphicsQualityLevel level);
        void Subscribe(IConfigurationManager cfg, Action onChanged);
    }

    private sealed class Entry<T>(CVarDef<T> cvar, T low, T medium, T high, T ultra) : IEntry
        where T : notnull
    {
        private T Get(GraphicsQualityLevel level) => level switch
        {
            GraphicsQualityLevel.Low => low,
            GraphicsQualityLevel.Medium => medium,
            GraphicsQualityLevel.High => high,
            _ => ultra,
        };

        public void Apply(IConfigurationManager cfg, GraphicsQualityLevel level)
            => cfg.SetCVar(cvar, Get(level));

        public bool Matches(IConfigurationManager cfg, GraphicsQualityLevel level)
            => AreEqual(cfg.GetCVar(cvar), Get(level));

        public void Subscribe(IConfigurationManager cfg, Action onChanged)
            => cfg.OnValueChanged(cvar, _ => onChanged());

        private static bool AreEqual(T a, T b)
        {
            if (typeof(T) == typeof(float))
                return MathHelper.CloseToPercent((float) (object) a, (float) (object) b);

            return EqualityComparer<T>.Default.Equals(a, b);
        }
    }

    private static Entry<T> E<T>(CVarDef<T> cvar, T low, T medium, T high, T ultra) where T : notnull
        => new(cvar, low, medium, high, ultra);

    public static readonly IReadOnlyList<IEntry> Entries =
    [
        E(CVars.LightResolutionScale, 0.5f, 0.5f, 0.5f, 1f),
        E(CVars.LightSoftShadows, false, true, true, true),
        E(CVars.LightBlur, true, true, true, true),

        // Use the graphics effects available in Pirate.
        E(CCVars.PirateSpriteAmbientOcclusion, false, true, true, true),
        E(CCVars.ParallaxLowQuality, true, false, false, false),
        E(GoobCVars.ParticleQuality, 1, 2, 3, 3),
        E(CCVars.PirateBloom, false, true, true, true),
        E(PirateVars.HeatHaze, false, true, true, true),
        E(CCVars.PirateLampGlow, false, false, true, true),
        E(CCVars.PirateLampGlowCone, false, false, true, true),
    ];

    public static void Apply(IConfigurationManager cfg, GraphicsQualityLevel level)
    {
        if (level == GraphicsQualityLevel.Custom)
            return;

        foreach (var entry in Entries)
        {
            entry.Apply(cfg, level);
        }
    }

    public static bool Matches(IConfigurationManager cfg, GraphicsQualityLevel level)
    {
        if (level == GraphicsQualityLevel.Custom)
            return true;

        foreach (var entry in Entries)
        {
            if (!entry.Matches(cfg, level))
                return false;
        }

        return true;
    }

}
