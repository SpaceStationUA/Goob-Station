// SPDX-License-Identifier: MIT
// Starlight #6672, see LICENSE-Starlight.txt

using Content.Shared.DeviceLinking;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Pirate.Shared.Power.CombustionTurbine;

[RegisterComponent]
public sealed partial class IgniterComponent : Component
{
    [DataField]
    public bool Enabled;

    [DataField]
    public ProtoId<SinkPortPrototype> TogglePort = "Toggle";

    [DataField]
    public ProtoId<SinkPortPrototype> OnPort = "On";

    [DataField]
    public ProtoId<SinkPortPrototype> OffPort = "Off";

    [DataField]
    public SoundSpecifier? ToggleSound = new SoundCollectionSpecifier("WelderOn");
}

[Serializable, NetSerializable]
public enum IgniterVisuals : byte
{
    Active,
}
