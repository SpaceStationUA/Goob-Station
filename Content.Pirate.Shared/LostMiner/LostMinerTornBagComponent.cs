// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Storage;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Pirate.Shared.LostMiner;

[RegisterComponent]
public sealed partial class LostMinerTornBagComponent : Component
{
    [DataField]
    public string Message = "lost-miner-bag-torn";

    [DataField(required: true)]
    public List<EntitySpawnEntry> Items = new();

    [DataField]
    public EntProtoId Scraps = "LostMinerClothScraps";

    [DataField]
    public SoundSpecifier? Sound;

    public bool Torn;
}
