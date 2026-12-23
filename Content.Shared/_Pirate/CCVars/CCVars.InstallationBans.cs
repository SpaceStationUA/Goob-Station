// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Configuration;

namespace Content.Shared.CCVar;

public sealed partial class CCVars
{
    public static readonly CVarDef<bool> PirateInstallationBans =
        CVarDef.Create("pirate.installation_bans", true, CVar.SERVERONLY);
}
