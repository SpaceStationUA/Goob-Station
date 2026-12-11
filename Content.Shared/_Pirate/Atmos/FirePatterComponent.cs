// SPDX-License-Identifier: MIT
// Adapted from Starlight #7663.

using Robust.Shared.GameStates;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._Pirate.Atmos;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentPause]
public sealed partial class FirePatterComponent : Component
{
    [DataField(serverOnly: true, customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextPat;

    [DataField]
    public TimeSpan Cooldown = TimeSpan.FromSeconds(1);

    [DataField]
    public int Stacks = -1;

    [DataField]
    public int PatDamage = 5;

    [DataField]
    public bool CanFirePat = true;
}

[RegisterComponent, NetworkedComponent]
public sealed partial class CanBeFirePattedComponent : Component
{
    [DataField]
    public bool CanBeFirePatted = true;
}
