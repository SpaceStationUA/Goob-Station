// SPDX-License-Identifier: MIT
// Starlight fbb8161b. Pirate starts with penalties disabled to avoid charging cargo for griefing.
using Robust.Shared.Configuration;

namespace Content.Shared._Pirate.CCVars;

public sealed partial class PirateVars
{
    public static readonly CVarDef<float> TamperSealRewardMultiplier =
        CVarDef.Create("cargo.tamper_seal_reward_mult", 0.1f, CVar.SERVERONLY);

    public static readonly CVarDef<float> TamperSealPenaltyMultiplier =
        CVarDef.Create("cargo.tamper_seal_penalty_mult", 0f, CVar.SERVERONLY);

    public static readonly CVarDef<float> TamperSealRefundMultiplier =
        CVarDef.Create("cargo.tamper_seal_refund_mult", 0f, CVar.SERVERONLY);
}
