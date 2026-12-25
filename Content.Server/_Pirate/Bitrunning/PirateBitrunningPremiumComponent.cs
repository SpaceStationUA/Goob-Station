// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.FixedPoint;

namespace Content.Server._Pirate.Bitrunning;

public enum PirateBitrunningUpgrade : byte
{
    Repeater,
    Resonator,
    Bounty,
    IceWing,
    MinerEye,
    TailSpike,
    DemonClaws,
    VortexTalisman,
    DemonCube,
}

[RegisterComponent]
public sealed partial class PirateBitrunningPremiumComponent : Component
{
    [DataField(required: true)]
    public PirateBitrunningUpgrade Effect;

    public EntityUid? LastTarget;
    public TimeSpan MarkExpires;
    public TimeSpan NextSummon;
    public Dictionary<string, FixedPoint2>? Bounties;
}

[RegisterComponent, UnsavedComponent]
public sealed partial class PirateBitrunningShotComponent : Component
{
    public EntityUid? RepeaterGun;
    public EntityUid? Resonator;
    public EntityUid? Bounty;
}

[RegisterComponent, UnsavedComponent]
public sealed partial class PirateBitrunningBountyTargetComponent : Component
{
    public readonly HashSet<EntityUid> Assists = new();
}

[RegisterComponent, UnsavedComponent]
public sealed partial class PirateBitrunningMinerWardComponent : Component
{
    public TimeSpan Expires;
}
