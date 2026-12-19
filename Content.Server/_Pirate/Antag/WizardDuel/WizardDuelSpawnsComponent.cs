// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._Pirate.Antag.WizardDuel;

[RegisterComponent, Access(typeof(WizardDuelSpawnsSystem))]
public sealed partial class WizardDuelSpawnsComponent : Component
{
    public readonly Dictionary<EntProtoId, MapCoordinates> BySchool = new();
}
