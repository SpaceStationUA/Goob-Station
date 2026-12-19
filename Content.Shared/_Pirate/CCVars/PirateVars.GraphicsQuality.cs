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
