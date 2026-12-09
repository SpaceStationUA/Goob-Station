// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Audio;

namespace Content.Shared._Pirate.Tools;

// UseDelay is reset after every do-after, including cancelled ones.
[RegisterComponent]
public sealed partial class ToolStartSoundComponent : Component
{
    [DataField(required: true)]
    public SoundSpecifier Sound = default!;
}
