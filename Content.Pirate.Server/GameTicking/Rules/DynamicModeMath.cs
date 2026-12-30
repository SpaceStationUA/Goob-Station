// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Pirate.Server.GameTicking.Rules.Components;

namespace Content.Pirate.Server.GameTicking.Rules;

public readonly record struct DynamicCrew(int Players, int Security, int Medical, int Command);

public static class DynamicModeMath
{
    public static float StartingBudget(DynamicModeComponent mode, DynamicCrew ready)
    {
        var baseBudget = MathF.Max(mode.MinBudget, ready.Players * mode.BudgetPerPlayer);
        return MathF.Floor(baseBudget * SecurityMultiplier(mode, ready) * MedicalMultiplier(mode, ready));
    }

    public static float SecurityMultiplier(DynamicModeComponent mode, DynamicCrew ready)
    {
        var expected = MathF.Max(1f, ready.Players) / mode.PlayersPerSecurity;
        return Math.Clamp(mode.SecurityBase + mode.SecurityScale * ready.Security / expected,
            mode.SecurityMultiplierMin,
            mode.SecurityMultiplierMax);
    }

    public static float MedicalMultiplier(DynamicModeComponent mode, DynamicCrew ready)
    {
        return ready.Medical < mode.MedicalMultipliers.Count ? mode.MedicalMultipliers[ready.Medical] : 1f;
    }

    public static int AntagCap(DynamicModeComponent mode, int players)
    {
        return Math.Max(1, (int) MathF.Ceiling((float) players / mode.PlayersPerAntag));
    }

    public static float ThreatWeight(DynamicModeComponent mode, DynamicThreatEntry threat, DynamicCrew crew, int antags)
    {
        var freeSecurity = MathF.Max(0f, crew.Security - antags * mode.SecurityPerAntag);
        return threat.Weight
               * MathF.Pow(mode.MissingSecurityFactor, MathF.Max(0f, threat.Security - freeSecurity))
               * MathF.Pow(mode.MissingMedicalFactor, Math.Max(0, threat.Medical - crew.Medical))
               * MathF.Pow(mode.MissingCrewFactor, Math.Max(0, threat.Crew - crew.Players));
    }
}
