// SPDX-FileCopyrightText: 2026 Pirate
//
// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Server._Pirate.Bitrunning;

[RegisterComponent, Access(typeof(PirateGondolaMutationSystem))]
public sealed partial class PirateGondolaMutationComponent : Component
{
    public TimeSpan StartTime;
    public TimeSpan TransformTime;
    public TimeSpan EndTime;
    public TimeSpan NextStageTime;
    public int Stage;
}
