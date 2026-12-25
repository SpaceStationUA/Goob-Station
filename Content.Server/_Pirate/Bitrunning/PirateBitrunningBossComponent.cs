// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared._Pirate.Bitrunning;

namespace Content.Server._Pirate.Bitrunning;

public sealed class PirateBitrunningBossDefeatedEvent(EntityUid grid) : EntityEventArgs
{
    public EntityUid Grid { get; } = grid;
}

public enum PirateBitrunningBossKind : byte
{
    AshDrake,
    BloodDrunkMiner,
    Bubblegum,
    Colossus,
    Hierophant,
    Wendigo,
}

public readonly record struct PirateBitrunningBossStrike(
    PirateBitrunningBossWarning Warning,
    int Damage,
    Vector2? Destination);

[RegisterComponent]
public sealed partial class PirateBitrunningBossComponent : Component
{
    [DataField(required: true)]
    public PirateBitrunningBossKind Kind;

    [DataField(required: true)]
    public string Domain = string.Empty;

    public EntityUid Grid;
    public Vector2? Shelter;
    public bool Defeated;
    public bool SawOpen;
    public bool Airborne;
    public int Pattern;
    public int ComboLeft;
    public Vector2i Chaser;
    public TimeSpan NextThink;
    public TimeSpan NextAttack;
    public TimeSpan NextMelee;
    public TimeSpan NextSawChange;
    public readonly List<PirateBitrunningBossStrike> Pending = new();
}

// Both player avatars and temporary support roles can fight a domain boss.
[RegisterComponent]
public sealed partial class PirateBitrunningCombatantComponent : Component;
