// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate port of AdventureTimeSS14/space_station_ADT, Inconnu Arena (8393b608).

using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Shared._Pirate.ArenaConsole.Components;

[RegisterComponent]
public sealed partial class ADTArenaDuelRuleComponent : Component
{
    [DataField(required: true)]
    public List<EntProtoId> Weapons = new();

    [ViewVariables]
    public EntProtoId? Weapon;
}

[RegisterComponent]
public sealed partial class ADTArenaRaceRuleComponent : Component
{
    [DataField]
    public int Laps = 3;

    [DataField]
    public int Bots = 2;

    [DataField]
    public EntProtoId BotKart = "ADTArenaKartBot";

    [DataField]
    public SoundSpecifier CheckpointSound = new SoundPathSpecifier("/Audio/_Pirate/Arena/checkpoint.ogg");

    [DataField]
    public SoundSpecifier LapSound = new SoundPathSpecifier("/Audio/_Pirate/Arena/lap.ogg");

    [ViewVariables]
    public int Checkpoints;

    [ViewVariables]
    public List<EntityUid> Waypoints = new();

    [ViewVariables]
    public Dictionary<ADTArenaTeam, int> NextCheckpoint = new();

    [ViewVariables]
    public Dictionary<ADTArenaTeam, int> CompletedLaps = new();

    [ViewVariables]
    public Dictionary<ADTArenaTeam, TimeSpan> LapStart = new();

    [ViewVariables]
    public TimeSpan? BestLap;

    [ViewVariables]
    public Dictionary<EntityUid, int> BotNextCheckpoint = new();

    [ViewVariables]
    public Dictionary<EntityUid, int> BotLaps = new();
}
