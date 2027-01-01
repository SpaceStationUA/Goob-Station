// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate port of AdventureTimeSS14/space_station_ADT, Inconnu Arena (8393b608).

using System.Numerics;
using Content.Shared._Pirate.ArenaConsole;
using Content.Shared._Pirate.ArenaConsole.Components;

namespace Content.Server._Pirate.ArenaConsole;

[RegisterComponent]
public sealed partial class ADTArenaTanksSimComponent : Component
{
    [ViewVariables]
    public List<ADTArenaTanksSimTank> Tanks = new();

    [ViewVariables]
    public List<ADTArenaTanksSimShell> Shells = new();

    [ViewVariables]
    public List<int> Queue = new();

    [ViewVariables]
    public List<Vector2> EnemySpawns = new();

    [ViewVariables]
    public Dictionary<ADTArenaTeam, Vector2> PlayerSpawns = new();

    [ViewVariables]
    public Dictionary<Vector2i, ADTArenaTeam> Bases = new();

    [ViewVariables]
    public Dictionary<ADTArenaTeam, TimeSpan> RespawnAt = new();

    [ViewVariables]
    public TimeSpan NextEnemySpawn;

    [ViewVariables]
    public TimeSpan PhaseEnd;

    [ViewVariables]
    public int SpawnIndex;

    [ViewVariables]
    public int NextId;

    [ViewVariables]
    public int Bots;
}

public sealed class ADTArenaTanksSimTank
{
    public int Id;
    public int Skin;
    public ADTArenaTeam? Team;
    public Vector2 Position;
    public ADTArenaTanksDirection Facing;
    public bool Moving;
    public bool Blocked;
    public bool Fire;
    public float Speed;
    public float ShellSpeed;
    public float Budget;
    public int Sync;
    public TimeSpan FireDelay;
    public TimeSpan NextShot;
    public TimeSpan ShieldUntil;
    public int Health;
    public int Points;
    public bool Shooting;
    public bool HuntsBase;
    public TimeSpan NextThink;
    public TimeSpan WanderUntil;
    public ADTArenaTanksDirection Wander;
    public List<Vector2i> Path = new();
}

public sealed class ADTArenaTanksSimShell
{
    public int Id;
    public ADTArenaTanksSimTank Owner = default!;
    public Vector2 Position;
    public ADTArenaTanksDirection Facing;
    public float Speed;
    public bool Spent;
}
