// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Actions;
using Robust.Shared.Audio;
using Robust.Shared.Serialization;

namespace Content.Pirate.Shared.AntagArsenal;

public sealed partial class SummonSteelChairActionEvent : InstantActionEvent;

[Serializable, NetSerializable, DataDefinition]
public sealed partial class WrestlingPerformedEvent : EntityEventArgs
{
    [DataField(required: true)]
    public SoundSpecifier Sound = default!;

    [DataField]
    public TimeSpan SelfKnockdownTime;
}
