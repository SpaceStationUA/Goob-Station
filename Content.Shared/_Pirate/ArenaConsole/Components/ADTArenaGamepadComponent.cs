// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate port of AdventureTimeSS14/space_station_ADT, Inconnu Arena (8393b608).

using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.ArenaConsole.Components;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ADTArenaGamepadComponent : Component
{
    [DataField(required: true), AutoNetworkedField]
    public ADTArenaTeam Team;

    [ViewVariables, AutoNetworkedField]
    public EntityUid? Console;
}
