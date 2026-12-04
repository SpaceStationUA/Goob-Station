// SPDX-License-Identifier: AGPL-3.0-or-later
using Robust.Shared.Configuration;

namespace Content.Pirate.Shared.BluespaceArtillery;

[CVarDefs]
public sealed class BluespaceArtilleryCVars
{
    /// <summary>Master switch. Set to false to make the cannon unusable on the live server.</summary>
    public static readonly CVarDef<bool> Enabled =
        CVarDef.Create("bsa.enabled", true, CVar.SERVERONLY);

    /// <summary>
    /// Seconds from pressing Fire to the shot. The supplied charge sound builds up and peaks at
    /// about 15 s, so keep this at 15 unless you change the sound.
    /// </summary>
    public static readonly CVarDef<float> ChargeTime =
        CVarDef.Create("bsa.charge_time", 14.7f, CVar.SERVERONLY);

    /// <summary>Seconds between two shots.</summary>
    public static readonly CVarDef<float> Cooldown =
        CVarDef.Create("bsa.cooldown", 300f, CVar.SERVERONLY);

    /// <summary>Explosion prototype id.</summary>
    public static readonly CVarDef<string> ExplosionType =
        CVarDef.Create("bsa.explosion_type", "Default", CVar.SERVERONLY);

    public static readonly CVarDef<float> ExplosionTotalIntensity =
        CVarDef.Create("bsa.explosion_total_intensity", 6000f, CVar.SERVERONLY);

    public static readonly CVarDef<float> ExplosionSlope =
        CVarDef.Create("bsa.explosion_slope", 12f, CVar.SERVERONLY);

    public static readonly CVarDef<float> ExplosionMaxTileIntensity =
        CVarDef.Create("bsa.explosion_max_tile_intensity", 80f, CVar.SERVERONLY);

    public static readonly CVarDef<bool> Announce =
        CVarDef.Create("bsa.announce", true, CVar.SERVERONLY);

    // Sniper mode: a real explosion with a huge peak and a very steep falloff so it covers only a few tiles.
    // The step is slope / 2 per ring, total is the budget spent on those rings: raise total for a bigger area,
    // lower it for a smaller one. Tune in-game.
    public static readonly CVarDef<float> SniperTotalIntensity =
        CVarDef.Create("bsa.sniper_total_intensity", 15000f, CVar.SERVERONLY);

    public static readonly CVarDef<float> SniperSlope =
        CVarDef.Create("bsa.sniper_slope", 2000f, CVar.SERVERONLY);

    public static readonly CVarDef<float> SniperMaxTileIntensity =
        CVarDef.Create("bsa.sniper_max_tile_intensity", 5000f, CVar.SERVERONLY);
}
