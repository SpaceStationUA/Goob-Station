// SPDX-License-Identifier: AGPL-3.0-or-later
using Robust.Shared.Configuration;

namespace Content.Pirate.Shared.BluespaceArtillery;

[CVarDefs]
public sealed class BluespaceArtilleryCVars
{
    public static readonly CVarDef<bool> Enabled =
        CVarDef.Create("bsa.enabled", true, CVar.SERVERONLY);

    // Keep the charge time aligned with the sound peak.
    public static readonly CVarDef<float> ChargeTime =
        CVarDef.Create("bsa.charge_time", 14.7f, CVar.SERVERONLY);

    public static readonly CVarDef<float> Cooldown =
        CVarDef.Create("bsa.cooldown", 300f, CVar.SERVERONLY);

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
    public static readonly CVarDef<float> SniperTotalIntensity =
        CVarDef.Create("bsa.sniper_total_intensity", 15000f, CVar.SERVERONLY);

    public static readonly CVarDef<float> SniperSlope =
        CVarDef.Create("bsa.sniper_slope", 2000f, CVar.SERVERONLY);

    public static readonly CVarDef<float> SniperMaxTileIntensity =
        CVarDef.Create("bsa.sniper_max_tile_intensity", 5000f, CVar.SERVERONLY);
}
