// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Shared._Lavaland.Legion;

[RegisterComponent]
public sealed partial class LegionRabbleComponent : Component
{
    [DataField]
    public float HitPoints = 5f;

    [DataField]
    public TimeSpan FuseTime = TimeSpan.FromSeconds(2);

    [DataField]
    public EntProtoId CoreProto = "LegionCoreInert";

    [DataField]
    public EntProtoId Effect = "EffectLegionCoreDestroyed";

    [DataField]
    public EntProtoId ProjectileProto = "LegionBoneProjectile";

    [DataField]
    public int ProjectileCount = 9;

    [DataField]
    public float ProjectileSpeed = 14f;

    [DataField]
    public SoundSpecifier ScreamSound = new SoundPathSpecifier("/Audio/Animals/monkey_scream.ogg");

    [DataField]
    public SoundSpecifier BurstSound = new SoundPathSpecifier("/Audio/Effects/gib1.ogg");

    public TimeSpan? ExplodeAt;
}
