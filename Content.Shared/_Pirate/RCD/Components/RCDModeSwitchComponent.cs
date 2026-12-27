// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.RCD;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.RCD.Components;

[Serializable, NetSerializable]
public enum RCDModeSwitchVisuals : byte
{
    Mode,
}

/// <summary>
/// Switches an RCD between several construction tool modes, such as RCD and RPD.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class RCDModeSwitchComponent : Component
{
    [DataField(required: true)]
    public List<RCDModeSwitchMode> Modes = new();

    [DataField, AutoNetworkedField]
    public int CurrentMode;

    [DataField]
    public SoundSpecifier SwitchSound = new SoundCollectionSpecifier("sparks");

    [ViewVariables]
    public Dictionary<int, ProtoId<RCDPrototype>> LastPrototypes = new();
}

[DataDefinition]
public sealed partial class RCDModeSwitchMode
{
    [DataField(required: true)]
    public string Name = string.Empty;

    [DataField]
    public bool IsRpd;

    [DataField(required: true)]
    public HashSet<ProtoId<RCDPrototype>> AvailablePrototypes = new();

    [DataField]
    public ProtoId<RCDPrototype>? DefaultPrototype;
}
