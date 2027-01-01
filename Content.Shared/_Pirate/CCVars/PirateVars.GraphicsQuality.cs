// SPDX-FileCopyrightText: 2024-2026 Starlight contributors (Rinary1, #7701)
// SPDX-License-Identifier: MIT

using Robust.Shared.Configuration;

namespace Content.Shared._Pirate.CCVars;

public sealed partial class PirateVars
{
    /// <summary>
    /// Graphics preset in use, a <see cref="GraphicsQualityLevel"/>.
    /// <see cref="GraphicsQualityLevel.Custom"/> means the player set options by himself.
    /// </summary>
    public static readonly CVarDef<int> GraphicsQuality =
        CVarDef.Create("graphics.quality", (int) GraphicsQualityLevel.Custom, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Whether the client picks the graphics preset by itself and lowers it when the frame rate stays low in game.
    /// </summary>
    public static readonly CVarDef<bool> GraphicsQualityAuto =
        CVarDef.Create("graphics.quality_auto", false, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Automatic preset steps down while the average frame rate in game stays under this.
    /// </summary>
    public static readonly CVarDef<int> GraphicsQualityAutoMinFps =
        CVarDef.Create("graphics.quality_auto_min_fps", 40, CVar.CLIENTONLY | CVar.ARCHIVE);
    public static readonly CVarDef<bool> RenderingPresetInitialized =
        CVarDef.Create("graphics.rendering_preset_initialized", false, CVar.CLIENTONLY | CVar.ARCHIVE);

    // Last manual profile. Keep the values typed and archived so changing presets survives a restart.
    public static readonly CVarDef<float> CustomLightResolution =
        CVarDef.Create("graphics.custom_light_resolution", 0.5f, CVar.CLIENTONLY | CVar.ARCHIVE);
    public static readonly CVarDef<bool> CustomSoftShadows =
        CVarDef.Create("graphics.custom_soft_shadows", true, CVar.CLIENTONLY | CVar.ARCHIVE);
    public static readonly CVarDef<bool> CustomLightBlur =
        CVarDef.Create("graphics.custom_light_blur", true, CVar.CLIENTONLY | CVar.ARCHIVE);
    public static readonly CVarDef<bool> CustomAmbientOcclusion =
        CVarDef.Create("graphics.custom_ambient_occlusion", true, CVar.CLIENTONLY | CVar.ARCHIVE);
    public static readonly CVarDef<bool> CustomParallax =
        CVarDef.Create("graphics.custom_parallax", false, CVar.CLIENTONLY | CVar.ARCHIVE);
    public static readonly CVarDef<int> CustomParticles =
        CVarDef.Create("graphics.custom_particles", 3, CVar.CLIENTONLY | CVar.ARCHIVE);
    public static readonly CVarDef<bool> CustomBloom =
        CVarDef.Create("graphics.custom_bloom", true, CVar.CLIENTONLY | CVar.ARCHIVE);
    public static readonly CVarDef<bool> CustomHeatHaze =
        CVarDef.Create("graphics.custom_heat_haze", true, CVar.CLIENTONLY | CVar.ARCHIVE);
    public static readonly CVarDef<bool> CustomLampGlow =
        CVarDef.Create("graphics.custom_lamp_glow", true, CVar.CLIENTONLY | CVar.ARCHIVE);
    public static readonly CVarDef<bool> CustomLampGlowCone =
        CVarDef.Create("graphics.custom_lamp_glow_cone", true, CVar.CLIENTONLY | CVar.ARCHIVE);
    public static readonly CVarDef<bool> CustomSoftLight =
        CVarDef.Create("graphics.custom_soft_light", true, CVar.CLIENTONLY | CVar.ARCHIVE);
    public static readonly CVarDef<bool> CustomBounceLight =
        CVarDef.Create("graphics.custom_bounce_light", true, CVar.CLIENTONLY | CVar.ARCHIVE);
    public static readonly CVarDef<bool> CustomBounceDetail =
        CVarDef.Create("graphics.custom_bounce_detail", true, CVar.CLIENTONLY | CVar.ARCHIVE);
    public static readonly CVarDef<int> CustomBounceRays =
        CVarDef.Create("graphics.custom_bounce_rays", 8, CVar.CLIENTONLY | CVar.ARCHIVE);
    public static readonly CVarDef<float> CustomBounceResolution =
        CVarDef.Create("graphics.custom_bounce_resolution", 0.5f, CVar.CLIENTONLY | CVar.ARCHIVE);
    public static readonly CVarDef<bool> CustomDustMotes =
        CVarDef.Create("graphics.custom_dust_motes", true, CVar.CLIENTONLY | CVar.ARCHIVE);
    public static readonly CVarDef<bool> CustomAreaTints =
        CVarDef.Create("graphics.custom_area_tints", true, CVar.CLIENTONLY | CVar.ARCHIVE);
    public static readonly CVarDef<bool> CustomVignette =
        CVarDef.Create("graphics.custom_vignette", true, CVar.CLIENTONLY | CVar.ARCHIVE);
    public static readonly CVarDef<bool> CustomFilmGrain =
        CVarDef.Create("graphics.custom_film_grain", true, CVar.CLIENTONLY | CVar.ARCHIVE);
}

/// <summary>
/// Graphics presets, from the cheapest to the most expensive.
/// </summary>
public enum GraphicsQualityLevel
{
    Low = 0,
    Medium = 1,
    High = 2,
    Ultra = 3,
    Custom = 4,
}
