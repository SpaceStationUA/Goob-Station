// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Prototypes;

namespace Content.Server._Pirate.StationAi;

[RegisterComponent]
public sealed partial class StationAiPdaOwnerComponent : Component
{
    public const string Container = "station_ai_pda";

    [DataField]
    public EntProtoId Device = "StationAiPDA";
}
