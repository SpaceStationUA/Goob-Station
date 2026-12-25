// SPDX-FileCopyrightText: 2026 Pirate
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Configuration;

namespace Content.Shared._Pirate.CCVars;

public sealed partial class PirateVars
{
    public static readonly CVarDef<bool> ChatDraft =
        CVarDef.Create("pirate.chat_draft", false, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<bool> AnnouncementHud =
        CVarDef.Create("pirate.announcement_hud", false, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<float> AnnouncementHudX =
        CVarDef.Create("pirate.announcement_hud_x", 0.5f, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<float> AnnouncementHudY =
        CVarDef.Create("pirate.announcement_hud_y", 0.12f, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<int> AnnouncementHudSize =
        CVarDef.Create("pirate.announcement_hud_size", 13, CVar.ARCHIVE | CVar.CLIENTONLY);

    public static readonly CVarDef<string> AnnouncementHudColor =
        CVarDef.Create("pirate.announcement_hud_color", "#FFDF99FF", CVar.ARCHIVE | CVar.CLIENTONLY);
}
