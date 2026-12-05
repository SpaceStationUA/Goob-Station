// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Shared._Pirate.Snow;

[ByRefEvent]
public readonly record struct SnowSolutionChangedEvent(EntityUid Owner, string SolutionName)
{
    public const string SnowReagent = "PirateSnow";
}
