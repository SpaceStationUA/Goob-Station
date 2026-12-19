using Robust.Shared.Configuration;

namespace Content.Goobstation.Shared.MisandryBox.Thunderdome;

[CVarDefs]
public sealed class ThunderdomeCVars
{
    public static readonly CVarDef<bool> ThunderdomeEnabled =
        CVarDef.Create("thunderdome.enabled", true, CVar.SERVER | CVar.REPLICATED);

    // Pirate: number of connected players on first entry. Zero disables the large map.
    public static readonly CVarDef<int> LargeArenaPlayers =
        CVarDef.Create("thunderdome.large_arena_players", 40, CVar.SERVERONLY);

    public static readonly CVarDef<bool> ThunderdomeRefill =
        CVarDef.Create("thunderdome.refill", true, CVar.SERVER | CVar.REPLICATED);
}
