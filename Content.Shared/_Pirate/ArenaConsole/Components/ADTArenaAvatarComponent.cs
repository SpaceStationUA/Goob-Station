// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate port of AdventureTimeSS14/space_station_ADT, Inconnu Arena (8393b608).

using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._Pirate.ArenaConsole.Components;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ADTArenaAvatarComponent : Component
{
    [DataField]
    public EntProtoId ExitAction = "ADTActionArenaExit";

    [ViewVariables]
    public EntityUid? Console;

    [ViewVariables]
    public EntityUid? Player;

    [DataField, AutoNetworkedField]
    public ADTArenaTeam Team;

    [DataField, AutoNetworkedField]
    public Dictionary<ADTArenaTeam, int> Scores = new();

    [DataField, AutoNetworkedField]
    public bool Teamplay;

    [DataField, AutoNetworkedField]
    public int WinScore;

    [DataField, AutoNetworkedField]
    public string Info = string.Empty;

    [DataField, AutoNetworkedField]
    public string Banner = string.Empty;
}
