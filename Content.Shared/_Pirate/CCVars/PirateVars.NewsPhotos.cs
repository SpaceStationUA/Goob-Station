// SPDX-License-Identifier: MIT

using Robust.Shared.Configuration;

namespace Content.Shared._Pirate.CCVars;

public sealed partial class PirateVars
{
    public static readonly CVarDef<int> NewsPhotoViewRateLimitCount =
        CVarDef.Create("news.photo_view_rate_limit_count", 2, CVar.SERVERONLY);

    public static readonly CVarDef<float> NewsPhotoViewRateLimitPeriod =
        CVarDef.Create("news.photo_view_rate_limit_period", 1f, CVar.SERVERONLY);
}
