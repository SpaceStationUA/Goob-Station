// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._Lavaland.Legion;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CoreStabilizerComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool Used;

    [DataField]
    public SoundSpecifier? UseSound;
}

[Serializable, NetSerializable]
public enum CoreStabilizerVisuals : byte
{
    Used,
}
