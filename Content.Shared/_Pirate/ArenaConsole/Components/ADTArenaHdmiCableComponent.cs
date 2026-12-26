// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate port of AdventureTimeSS14/space_station_ADT, Inconnu Arena (8393b608).

using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared._Pirate.ArenaConsole.Components;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ADTArenaHdmiCableComponent : Component
{
    [DataField]
    public float Length = 3f;

    [DataField]
    public SpriteSpecifier Rope = new SpriteSpecifier.Texture(new ResPath("/Textures/_Pirate/Objects/Fun/ArenaConsole/hdmi_rope.png"));

    [DataField, AutoNetworkedField]
    public EntityUid? Console;

    [DataField, AutoNetworkedField]
    public EntityUid? Tv;
}

[RegisterComponent]
public sealed partial class ADTArenaCableHolderComponent : Component
{
    [ViewVariables]
    public EntityUid? Cable;
}

[RegisterComponent]
public sealed partial class ADTArenaDiscComponent : Component
{
    [DataField(required: true)]
    public ProtoId<ADTArenaGamePrototype> Game;
}
