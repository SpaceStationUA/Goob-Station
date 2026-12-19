// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Contraband;
using Robust.Shared.Prototypes;

namespace Content.Shared._Pirate.Contraband;

public enum DetectorGrade : byte
{
    None,
    Minor,
    Restricted,
    Dangerous,
}

public static class DetectorGrades
{
    // Starlight #6457 adapted to Pirate's three HUD levels. Keep the original legal category.
    public static DetectorGrade Grade(ProtoId<ContrabandSeverityPrototype> severity) => severity.Id switch
    {
        "Minor" or "Honkraband" or "RevMinor" => DetectorGrade.Minor,
        "Restricted" or "Major" => DetectorGrade.Restricted,
        _ => DetectorGrade.Dangerous,
    };
}
