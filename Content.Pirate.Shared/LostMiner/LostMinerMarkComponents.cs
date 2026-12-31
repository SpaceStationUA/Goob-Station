// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Damage;

namespace Content.Pirate.Shared.LostMiner;

[RegisterComponent]
public sealed partial class LostMinerMarkerProjectileComponent : Component
{
    [DataField]
    public float Duration = 8f;

    [DataField]
    public DamageSpecifier BonusDamage = new();
}

[RegisterComponent]
public sealed partial class LostMinerMarkedComponent : Component
{
    [ViewVariables]
    public TimeSpan ExpireAt;

    [ViewVariables]
    public DamageSpecifier BonusDamage = new();
}
