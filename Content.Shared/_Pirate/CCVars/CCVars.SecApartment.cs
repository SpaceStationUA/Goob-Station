using Robust.Shared.Configuration;

namespace Content.Shared.CCVar;

public sealed partial class CCVars
{
    public static readonly CVarDef<int> MaxSquadNameLength =
        CVarDef.Create("game.max_squad_name", 16, CVar.SERVER | CVar.REPLICATED);
}
