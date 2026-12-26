// SPDX-License-Identifier: MIT

using Content.Shared.Silicons.Laws;

namespace Content.Server._Pirate.Silicons.Laws;

/// <summary>
/// Pirate: law providers live on chassis here. Keep the board copy with the mind and its
/// physical brain so that carrying an empty MMI over to another player cannot rewrite them.
/// </summary>
[RegisterComponent]
public sealed partial class ProgrammedBorgBrainComponent : Component
{
    public EntityUid? Brain;
    public EntityUid? WrittenChassis;
    public SiliconLawset Program = default!;
    public EntityUid? Chassis;
    public SiliconLawset? Previous;
    public SiliconLawset? Installed;
}
