// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Configuration;

namespace Content.Shared._Pirate.CCVars;

public sealed partial class PirateVars
{
    public static readonly CVarDef<string> DiscordPlayersWebhook =
        CVarDef.Create("pirate.discord_players_webhook", string.Empty, CVar.SERVERONLY | CVar.CONFIDENTIAL);
}
