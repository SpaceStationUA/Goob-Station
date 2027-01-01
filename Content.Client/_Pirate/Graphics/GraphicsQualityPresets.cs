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
        void Apply(IConfigurationManager cfg, GraphicsQualityLevel level, bool saveCustom);
        bool Matches(IConfigurationManager cfg, GraphicsQualityLevel level);
        void Subscribe(IConfigurationManager cfg, Action onChanged);
    }

    private sealed class Entry<T>(CVarDef<T> cvar, CVarDef<T> custom, T low, T medium, T high, T ultra) : IEntry
        where T : notnull
    {
        private T Get(GraphicsQualityLevel level) => level switch
        {
            GraphicsQualityLevel.Low => low,
            GraphicsQualityLevel.Medium => medium,
            GraphicsQualityLevel.High => high,
            _ => ultra,
        };

        public void Apply(IConfigurationManager cfg, GraphicsQualityLevel level, bool saveCustom)
        {
            if (saveCustom)
                cfg.SetCVar(custom, cfg.GetCVar(cvar));

            var value = level == GraphicsQualityLevel.Custom ? cfg.GetCVar(custom) : Get(level);
            cfg.SetCVar(cvar, value);
        }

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

    private static Entry<T> E<T>(CVarDef<T> cvar, CVarDef<T> custom, T low, T medium, T high, T ultra) where T : notnull
        => new(cvar, custom, low, medium, high, ultra);

    // Pirate: one adaptive manager for the existing profile and the new Goob effects.
    internal static readonly IReadOnlyList<IEntry> RenderingEntries =
    [
        E(GoobCVars.SoftLight, PirateVars.CustomSoftLight, false, true, true, true),
        E(GoobCVars.BounceLight, PirateVars.CustomBounceLight, false, false, true, true),
        E(GoobCVars.BounceLightDetail, PirateVars.CustomBounceDetail, false, false, true, true),
        E(GoobCVars.BounceLightRays, PirateVars.CustomBounceRays, 4, 6, 8, 12),
        E(GoobCVars.BounceLightResolution, PirateVars.CustomBounceResolution, 0.25f, 0.25f, 0.5f, 0.5f),
        E(GoobCVars.DustMotes, PirateVars.CustomDustMotes, false, false, true, true),
        E(GoobCVars.AreaTints, PirateVars.CustomAreaTints, false, true, true, true),
        E(GoobCVars.Vignette, PirateVars.CustomVignette, false, true, true, true),
        E(GoobCVars.FilmGrain, PirateVars.CustomFilmGrain, false, false, true, true),
    ];

    public static readonly IReadOnlyList<IEntry> Entries =
    [
        E(CVars.LightResolutionScale, PirateVars.CustomLightResolution, 0.5f, 0.5f, 0.5f, 1f),
        E(CVars.LightSoftShadows, PirateVars.CustomSoftShadows, false, true, true, true),
        E(CVars.LightBlur, PirateVars.CustomLightBlur, true, true, true, true),

        // Use the graphics effects available in Pirate.
        E(CCVars.PirateSpriteAmbientOcclusion, PirateVars.CustomAmbientOcclusion, false, true, true, true),
        E(CCVars.ParallaxLowQuality, PirateVars.CustomParallax, true, false, false, false),
        E(GoobCVars.ParticleQuality, PirateVars.CustomParticles, 1, 2, 3, 3),
        E(CCVars.PirateBloom, PirateVars.CustomBloom, false, true, true, true),
        E(PirateVars.HeatHaze, PirateVars.CustomHeatHaze, false, true, true, true),
        E(CCVars.PirateLampGlow, PirateVars.CustomLampGlow, false, false, true, true),
        E(CCVars.PirateLampGlowCone, PirateVars.CustomLampGlowCone, false, false, true, true),
        .. RenderingEntries,
    ];

    internal static GraphicsQualityLevel AutoStart(IConfigurationManager cfg, GraphicsQualityLevel current, int cores)
    {
        if (current != GraphicsQualityLevel.Custom)
            return current;

        // A manually configured profile may already match a cheaper preset.
        if (Matches(cfg, GraphicsQualityLevel.Low))
            return GraphicsQualityLevel.Low;

        return cores <= 2 || Matches(cfg, GraphicsQualityLevel.Medium)
            ? GraphicsQualityLevel.Medium
            : GraphicsQualityLevel.High;
    }

    public static void UseCurrentSettings(IConfigurationManager cfg)
    {
        cfg.SetCVar(PirateVars.GraphicsQualityAuto, false);
        cfg.SetCVar(PirateVars.GraphicsQuality, (int) GraphicsQualityLevel.Custom);
    }

    public static void Apply(IConfigurationManager cfg, GraphicsQualityLevel level)
    {
        // Capture only when leaving Custom. Automatic step-downs must never overwrite the backup.
        var current = (GraphicsQualityLevel) cfg.GetCVar(PirateVars.GraphicsQuality);
        var wasCustom = current == GraphicsQualityLevel.Custom || !Enum.IsDefined(current);
        if (wasCustom && level == GraphicsQualityLevel.Custom)
            return;

        foreach (var entry in Entries)
            entry.Apply(cfg, level, wasCustom);

        cfg.SetCVar(PirateVars.GraphicsQuality, (int) level);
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
