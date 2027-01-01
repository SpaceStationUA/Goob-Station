using Robust.Shared.Configuration;

namespace Content.Goobstation.Common.CCVar;

public sealed partial class GoobCVars
{
    public static readonly CVarDef<bool> SoftLight =
        CVarDef.Create("rendering.soft_light", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    // Pirate has existing CVars for bloom and adaptive graphics presets.
    public static readonly CVarDef<bool> BounceLight =
        CVarDef.Create("rendering.bounce_light", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> BounceLightDetail =
        CVarDef.Create("rendering.bounce_light_detail", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<int> BounceLightRays =
        CVarDef.Create("rendering.bounce_light_rays", 8, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<float> BounceLightResolution =
        CVarDef.Create("rendering.bounce_light_resolution", 0.5f, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> DustMotes =
        CVarDef.Create("rendering.dust_motes", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> AreaTints =
        CVarDef.Create("rendering.area_tints", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> Vignette =
        CVarDef.Create("rendering.vignette", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<float> VignetteStrength =
        CVarDef.Create("rendering.vignette_strength", 0.5f, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> FilmGrain =
        CVarDef.Create("rendering.film_grain", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<float> FilmGrainStrength =
        CVarDef.Create("rendering.film_grain_strength", 0.05f, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> HitColorSplit =
        CVarDef.Create("rendering.hit_color_split", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> RadiationGrain =
        CVarDef.Create("rendering.radiation_grain", true, CVar.CLIENTONLY | CVar.ARCHIVE);
}
