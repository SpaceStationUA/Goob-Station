// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Server._Pirate.StationAi;

/// <summary>
/// A personal device that cannot be removed from the AI or operated by another user.
/// </summary>
[RegisterComponent]
public sealed partial class StationAiPdaComponent : Component
{
    public const string Container = "station_ai_pda";
}
